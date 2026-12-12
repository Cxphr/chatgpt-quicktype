param([string]$Executable = (Join-Path (Split-Path -Parent $PSScriptRoot) 'work\guided-test\ChatGPT-QuickType.exe'))
$ErrorActionPreference = 'Stop'
if (Get-Process -Name ChatGPT-QuickType -ErrorAction SilentlyContinue) { throw 'Quittez QuickType avant le test.' }
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class GuidedCheck {
    [StructLayout(LayoutKind.Sequential)]
    struct Keyboard { public ushort Key, Scan; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct Mouse { public int X,Y; public uint Data, Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)]
    struct Payload { [FieldOffset(0)] public Keyboard Key; [FieldOffset(0)] public Mouse Mouse; }
    [StructLayout(LayoutKind.Sequential)]
    struct Input { public uint Type; public Payload Value; }
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint kind);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int GetWindowLong(IntPtr h, int index);
    delegate void WinEvent(IntPtr hook, uint kind, IntPtr h, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEvent callback, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int size);
    static readonly WinEvent observe = OnVisibility;
    static IntPtr observer;
    public static bool SawSend, SawReady, ReadyEnded, StatusPopup;
    public static void Observe(uint pid) {
        SawSend = SawReady = ReadyEnded = StatusPopup = false;
        observer = SetWinEventHook(0x8002, 0x8003, IntPtr.Zero, observe, pid, 0, 0);
        if (observer == IntPtr.Zero) throw new InvalidOperationException("Unable to observe test windows");
    }
    public static void EndObservation() { if (observer != IntPtr.Zero) UnhookWinEvent(observer); observer = IntPtr.Zero; }
    static void OnVisibility(IntPtr hook, uint kind, IntPtr h, int obj, int child, uint thread, uint time) {
        if (obj != 0 || child != 0) return;
        var title = new System.Text.StringBuilder(100);
        GetWindowText(h, title, title.Capacity);
        string name = title.ToString();
        if (name == "QuickType · Signal de réponse") {
            if (kind == 0x8002) SawReady = true;
            else ReadyEnded = true;
        }
        if (kind != 0x8002) return;
        if (name == "QuickType · Signal d’envoi" && !SawReady) SawSend = true;
        if (name.StartsWith("QuickType · Réponse prête") || name.StartsWith("QuickType · Response ready") ||
            name == "QuickType · Génération…" || name == "QuickType · Generating…")
            StatusPopup = true;
    }
    public static bool IsInvisibleSurface(IntPtr h) {
        Rect r;
        return GetWindowRect(h,out r) && r.Right-r.Left <= 4 && r.Bottom-r.Top <= 4 &&
               (GetWindowLong(h,-20) & 0x00080000) != 0;
    }
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flag);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
    public static void ClickTestWindow(IntPtr h, IntPtr child) {
        const uint flags = 0x53;
        if (!SetWindowPos(h,new IntPtr(-1),0,0,0,0,flags)) throw new InvalidOperationException("Could not reveal test window");
        Point previous;
        GetCursorPos(out previous);
        try {
            Rect r;
            if (!GetWindowRect(child,out r)) throw new InvalidOperationException("Test window invisible");
            var p=new Point { X=(r.Left+r.Right)/2,Y=(r.Top+r.Bottom)/2 };
            if (GetAncestor(WindowFromPoint(p),2)!=h) throw new InvalidOperationException("Target covered. No click sent.");
            SetCursorPos(p.X,p.Y);
            mouse_event(2,0,0,0,UIntPtr.Zero);
            mouse_event(4,0,0,0,UIntPtr.Zero);
        } finally {
            SetCursorPos(previous.X,previous.Y);
            SetWindowPos(h,new IntPtr(-2),0,0,0,0,flags);
        }
    }
    public static void Key(int key, bool up) {
        var input = new Input { Type = 1 };
        uint flags = (up ? 2u : 0u) | (key == 0xA3 || key == 0x25 ? 1u : 0u);
        input.Value.Key = new Keyboard { Key = (ushort)key, Scan = (ushort)MapVirtualKey((uint)key,0), Flags = flags, Extra = new UIntPtr(0x51544744) };
        if (SendInput(1, new[] {input}, Marshal.SizeOf(typeof(Input))) != 1) throw new InvalidOperationException("Test input failed");
    }
}
'@
$tree = [Windows.Automation.TreeScope]::Descendants
$all = [Windows.Automation.Condition]::TrueCondition
function Wait-For($test,[int]$seconds = 6) {
    $until = [DateTime]::UtcNow.AddSeconds($seconds)
    do {
        [Windows.Forms.Application]::DoEvents()
        $found = & $test
        if ($found) { return $found }
        Start-Sleep -Milliseconds 80
    } while ([DateTime]::UtcNow -lt $until)
    throw "Délai de test dépassé à la ligne $($MyInvocation.ScriptLineNumber)."
}
function Assert($pass,[string]$name) {
    if (!$pass) { throw "FAIL $name" }
    "PASS $name"
}
function Down([int]$key) { [GuidedCheck]::Key($key,$false); Start-Sleep -Milliseconds 15 }
function Up([int]$key) { [GuidedCheck]::Key($key,$true); Start-Sleep -Milliseconds 15 }
function Tap([int]$key) { Down $key; Up $key }
function Chord([int]$key) { Down 0xA2; try { Tap $key } finally { Up 0xA2 } }
function Double-Ctrl { Tap 0xA2; Start-Sleep -Milliseconds 45; Tap 0xA2 }
function Text-Of($doc) {
    $doc.GetCurrentPattern([Windows.Automation.TextPattern]::Pattern).DocumentRange.GetText(-1).Replace("`r`n","`n").Replace("`r","`n").TrimEnd("`n")
}
function Elements([IntPtr]$handle) { [Windows.Automation.AutomationElement]::FromHandle($handle).FindAll($tree,$all) }
function Window-ByName($name) {
    $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ProcessIdProperty, $app.Id)
    [Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Children,$condition) |
        Where-Object { $_.Current.Name -like $name -and !$_.Current.IsOffscreen } | Select-Object -First 1
}
function Focus-Document($notepad, $field) {
    $notepad.Refresh()
    $null = (New-Object -ComObject WScript.Shell).AppActivate($notepad.Id)
    [void][GuidedCheck]::SetForegroundWindow($notepad.MainWindowHandle)
    if ([GuidedCheck]::GetForegroundWindow() -ne $notepad.MainWindowHandle) {
        [GuidedCheck]::ClickTestWindow($notepad.MainWindowHandle,$notepad.MainWindowHandle)
    }
    $null = Wait-For { if ([GuidedCheck]::GetForegroundWindow() -eq $notepad.MainWindowHandle) { $true } }
    if ($field) { [GuidedCheck]::ClickTestWindow($notepad.MainWindowHandle,[IntPtr]$field.Current.NativeWindowHandle) }
    Start-Sleep -Milliseconds 180
}
function Open-Capture {
    Double-Ctrl
    $window = Wait-For { Window-ByName 'QuickType · *' }
    if ($window.Current.Name -ne 'QuickType · Capture') { throw "Capture inactive : $($window.Current.Name)" }
    $window
}
function Submit-Capture($box, [bool]$verifySignals = $false) {
    foreach ($key in 'T','E','S','T') { Tap ([int][char]$key) }
    $value = $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value
    if ($value -cne 'test') { throw 'Capture should contain exactly the typed request.' }
    [GuidedCheck]::Observe($app.Id)
    try {
        Tap 0x0D
        if ($sendFlicker) { $null = Wait-For { [GuidedCheck]::SawSend } 2 }
        if ($readyFlicker) {
            $null = Wait-For { [GuidedCheck]::SawReady -and [GuidedCheck]::ReadyEnded } 2
        } else {
            Start-Sleep -Milliseconds 750
            [Windows.Forms.Application]::DoEvents()
        }
        if ($verifySignals) {
            Assert ([GuidedCheck]::SawSend -eq $sendFlicker) 'Le signal à l’envoi respecte le réglage'
            Assert ([GuidedCheck]::SawReady -eq $readyFlicker) 'Le signal de réponse respecte le réglage'
            Assert (![GuidedCheck]::StatusPopup) 'Aucun message Génération ou Réponse prête affiché'
        }
    } finally { [GuidedCheck]::EndObservation() }
}
function Arm-Insertion {
    Double-Ctrl
    Assert (!(Window-ByName 'QuickType · Insertion guidée')) "Aucune fenêtre affichée à l’armement"
}
function Capture-Box($panel) {
    Wait-For {
        $focused = [Windows.Automation.AutomationElement]::FocusedElement
        if ($focused -and $focused.Current.ProcessId -eq $app.Id -and
            $focused.Current.ControlType -eq [Windows.Automation.ControlType]::Edit) { return $focused }
        $panel.FindAll($tree,$all) | Where-Object {
            $_.Current.ControlType -eq [Windows.Automation.ControlType]::Edit
        } | Select-Object -First 1
    }
}

$name = 'QuickType-guided-' + [guid]::NewGuid().ToString('N') + '.txt'
$prefFile = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'QuickType\settings.json'
$preferences = if (Test-Path -LiteralPath $prefFile) { Get-Content -LiteralPath $prefFile -Raw | ConvertFrom-Json }
$sendFlicker = $preferences.SubmitFlashEnabled -ne $false -and ($null -eq $preferences.SubmitFlashOpacity -or $preferences.SubmitFlashOpacity -gt 0)
$readyFlicker = $preferences.GenerationFlash -ne $false -and ($null -eq $preferences.ReadyFlashOpacity -or $preferences.ReadyFlashOpacity -gt 0)
$ctrlMs = if ($null -eq $preferences.DoubleCtrlWindowMs) { 350 } else { [Math]::Min(750, [Math]::Max(150, $preferences.DoubleCtrlWindowMs)) }
$file = Join-Path ([IO.Path]::GetTempPath()) $name
[IO.File]::WriteAllText($file,'')
$app = Start-Process $Executable -ArgumentList '--test-guided' -WindowStyle Hidden -PassThru
$notepad = $null
$other = $null
try {
    Start-Sleep -Milliseconds 850
    if ($app.HasExited) { throw "La version de test s’est arrêtée ($($app.ExitCode))." }
    Start-Process notepad.exe -ArgumentList ('"' + $file + '"')
    $notepad = Wait-For { Get-Process -Name notepad -ErrorAction SilentlyContinue | Where-Object {$_.MainWindowTitle.StartsWith($name)} | Select-Object -First 1 } 20
    Focus-Document $notepad
    $editor = Elements $notepad.MainWindowHandle | Where-Object {$_.Current.ControlType -eq [Windows.Automation.ControlType]::Document} | Select-Object -First 1
    if (!$editor -or (Text-Of $editor) -cne '') { throw 'Document de test indisponible ou non vide.' }
    if ([Windows.Automation.AutomationElement]::FocusedElement.Current.ControlType -eq [Windows.Automation.ControlType]::Button) {
        Tap 0x1B
        Start-Sleep -Milliseconds 160
    }
    [GuidedCheck]::ClickTestWindow($notepad.MainWindowHandle,[IntPtr]$editor.Current.NativeWindowHandle)
    Start-Sleep -Milliseconds 200
    $initialFocus = [Windows.Automation.AutomationElement]::FocusedElement.Current
    if ($initialFocus.NativeWindowHandle -ne $editor.Current.NativeWindowHandle) {
        throw "Éditeur de test non focalisé ($($initialFocus.ClassName) · $($initialFocus.Name))."
    }
    if ([GuidedCheck]::GetAsyncKeyState(0xA3) -lt 0) { Up 0xA3 }
    Chord 0x41
    Chord 0x25
    Tap 0xA2
    Start-Sleep -Milliseconds ($ctrlMs + 80)
    Tap 0xA2
    Tap 0x46
    Start-Sleep -Milliseconds 180
    $normal = Text-Of $editor
    if (!$normal) {
        $focused = [Windows.Automation.AutomationElement]::FocusedElement.Current
        "Test focus HWND $([GuidedCheck]::GetForegroundWindow()) / target $($notepad.MainWindowHandle), class $($focused.ClassName), focus handle $($focused.NativeWindowHandle), document handle $($editor.Current.NativeWindowHandle), Ctrl $([GuidedCheck]::GetAsyncKeyState(0x11)), Alt $([GuidedCheck]::GetAsyncKeyState(0x12))"
    }
    Assert ($normal -ieq 'f' -and !(Window-ByName 'QuickType · Capture')) "Ctrl ordinaire, raccourcis et taps espacés laissent passer le texte (résultat de test: [$normal])"
    Tap 0x08
    $panel = Open-Capture
    Assert ([GuidedCheck]::GetForegroundWindow().ToInt64() -eq $panel.Current.NativeWindowHandle) 'Le double Ctrl donne le focus à la capture'
    Assert ([GuidedCheck]::IsInvisibleSurface([IntPtr]$panel.Current.NativeWindowHandle)) 'Capture sur une surface transparente minimale'
    $box = Capture-Box $panel
    Submit-Capture $box $true
    Assert ((Text-Of $editor) -ceq '') 'Entrée valide la capture ; le Bloc-notes reste vide'
    Focus-Document $notepad $editor
    Arm-Insertion
    Down 0x46
    Down 0x46
    Up 0x46
    Assert ((Text-Of $editor) -ceq 'E') 'F produit E une seule fois, y compris avec répétition'
    Start-Sleep -Milliseconds 350
    Assert ((Text-Of $editor) -ceq 'E') 'Sans frappe, aucune insertion'
    Tap 0x46
    Assert ((Text-Of $editor) -ceq 'Es') 'La frappe suivante produit le caractère suivant'
    Tap 0x1B
    Tap 0x46
    Assert ((Text-Of $editor) -ceq ('Es' + $normal)) 'Échap rétablit la frappe normale'
    Chord 0x41
    Tap 0x08
    $panel = Open-Capture
    Tap 0x41
    Tap 0x1B
    Focus-Document $notepad $editor
    Assert ((Text-Of $editor) -ceq '' -and !(Window-ByName 'QuickType · Capture')) 'Échap annule et efface la capture'
    $panel = Open-Capture
    $box = Capture-Box $panel
    Submit-Capture $box
    Focus-Document $notepad $editor
    Arm-Insertion
    foreach ($key in 1..16) { Tap 0x46 }
    Assert ((Text-Of $editor) -ceq "Espace é`n  suite") 'Insertion complète, accents, saut de ligne et indentation'
    Tap 0x46
    Assert ((Text-Of $editor) -ceq ("Espace é`n  suite" + $normal)) 'Fin de réponse et retour à la frappe normale'
    Chord 0x41
    Tap 0x08
    $panel = Open-Capture
    $box = Capture-Box $panel
    Submit-Capture $box
    Focus-Document $notepad $editor
    Arm-Insertion
    Tap 0x46
    # This editor belongs to the test process, separate from Notepad and QuickType.
    $other = [Windows.Forms.Form]::new()
    $other.Text = 'QuickType · Fenêtre de test'
    $otherBox = [Windows.Forms.TextBox]::new()
    $otherBox.Dock = [Windows.Forms.DockStyle]::Fill
    $other.Controls.Add($otherBox)
    $other.Show()
    $handle = $other.Handle
    [void][GuidedCheck]::SetForegroundWindow($handle)
    if ([GuidedCheck]::GetForegroundWindow() -ne $handle) { [GuidedCheck]::ClickTestWindow($handle,$handle) }
    $null = $otherBox.Focus()
    [Windows.Forms.Application]::DoEvents()
    $null = Wait-For { if ([GuidedCheck]::GetForegroundWindow() -eq $handle) { $true } }
    Tap 0x46
    [Windows.Forms.Application]::DoEvents()
    Assert ((Text-Of $editor) -ceq 'E' -and $otherBox.Text -ceq $normal) "Changer d’application arrête l’insertion sans écrire dans la nouvelle cible"
} finally {
    if ($other) { $other.Dispose() }
    if (!$app.HasExited) { Stop-Process -Id $app.Id; $app.WaitForExit() }
    if ($notepad -and $editor) {
        Focus-Document $notepad
        $notepad.Refresh()
        if ($notepad.MainWindowTitle.TrimStart('*').StartsWith($name)) {
            $focused = [Windows.Automation.AutomationElement]::FocusedElement.Current
            if ($focused.NativeWindowHandle -eq $editor.Current.NativeWindowHandle) {
                Chord 0x53
                Start-Sleep -Milliseconds 400
                $notepad.Refresh()
                if ($notepad.MainWindowTitle.StartsWith($name)) {
                    Chord 0x57
                    Start-Sleep -Milliseconds 250
                    $notepad.Refresh()
                    if (!$notepad.MainWindowTitle.TrimStart('*').StartsWith($name)) {
                        Remove-Item -LiteralPath $file -ErrorAction SilentlyContinue
                    }
                }
            }
        }
    }
}
