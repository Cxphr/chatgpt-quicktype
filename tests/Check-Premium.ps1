param(
    [string]$Executable = (Join-Path (Split-Path -Parent $PSScriptRoot) 'ChatGPT-QuickType.exe'),
    [switch]$CancelProgressive
)
$ErrorActionPreference = 'Stop'
if (Get-Process -Name 'ChatGPT-QuickType' -ErrorAction SilentlyContinue) {
    throw 'Quittez QuickType avant le test.'
}
$preferences = Get-Content -Raw -LiteralPath "$env:LOCALAPPDATA\QuickType\settings.json" | ConvertFrom-Json
if (!$preferences.Model -or ($preferences.Progressive -ne [bool]$CancelProgressive)) {
    throw 'Sélectionnez un modèle local et le mode instantané avant le test.'
}
if ($CancelProgressive -and ($preferences.CancelShortcut -ne 'Esc' -or $preferences.CharactersPerSecond -gt 2)) {
    throw 'Pour tester Échap, réglez la vitesse à 1 ou 2 caractères par seconde et gardez Échap pour annuler.'
}
$keys = ''
foreach ($part in $preferences.ConfirmShortcut.Split('+')) {
    switch -Regex ($part) {
        '^Ctrl$' { $keys += '^' }
        '^Shift$' { $keys += '+' }
        '^Alt$' { $keys += '%' }
        '^F\d+$' { $keys += "{$part}" }
        default { throw 'Le test attend un raccourci sans la touche Windows.' }
    }
}

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class PremiumCheck {
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
}
'@
$desc = [Windows.Automation.TreeScope]::Descendants
$all = [Windows.Automation.Condition]::TrueCondition
function Await($condition, [int]$seconds) {
    $until = [DateTime]::UtcNow.AddSeconds($seconds)
    do {
        $value = & $condition
        if ($value) { return $value }
        Start-Sleep -Milliseconds 180
    } while ([DateTime]::UtcNow -lt $until)
    throw 'Délai dépassé pendant le test.'
}
function Value($element) { $element.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern) }
function UiTree([IntPtr]$hwnd) {
    [Windows.Automation.AutomationElement]::FromHandle($hwnd).FindAll($desc, $all)
}
function SameText([string]$text) { $text.Replace("`r`n","`n").Replace("`r","`n").TrimEnd("`n") }
$app = Start-Process -FilePath $Executable -ArgumentList '--open' -PassThru
$notepad = $null
$document = Join-Path ([IO.Path]::GetTempPath()) ('QuickType-premium-' + [guid]::NewGuid().ToString('N') + '.txt')
$shell = New-Object -ComObject WScript.Shell
try {
    $handle = Await { $app.Refresh(); if ($app.MainWindowHandle -ne [IntPtr]::Zero) { $app.MainWindowHandle } } 12
    $fields = @(UiTree $handle | Where-Object { $_.Current.ControlType -eq [Windows.Automation.ControlType]::Edit })
    if ($fields.Count -ne 2) { throw 'Champs de la fenêtre rapide introuvables.' }
    (Value $fields[0]).SetValue('Réponds uniquement par une courte salutation en français, avec le mot été.')
    $generate = UiTree $handle | Where-Object {
        $_.Current.ControlType -eq [Windows.Automation.ControlType]::Button -and $_.Current.Name -in 'Générer','Generate'
    } | Select-Object -First 1
    if ((Value $fields[1]).Current.Value) { throw 'La réponse a changé avant validation.' }
    $generate.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $answer = Await { (Value $fields[1]).Current.Value } 120
    'PASS Génération Ollama réelle après validation'
    [IO.File]::WriteAllText($document, '')
    Start-Process notepad.exe -ArgumentList ('"' + $document + '"')
    $leaf = [IO.Path]::GetFileName($document)
    $notepad = Await { Get-Process -Name notepad -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle.StartsWith($leaf) } | Select-Object -First 1 } 15
    [void][PremiumCheck]::SetForegroundWindow($notepad.MainWindowHandle)
    $edit = UiTree $notepad.MainWindowHandle | Where-Object { $_.Current.ControlType -eq [Windows.Automation.ControlType]::Document } | Select-Object -First 1
    if (!$edit) { throw 'Éditeur du Bloc-notes introuvable.' }
    function DocumentText {
        SameText ($edit.GetCurrentPattern([Windows.Automation.TextPattern]::Pattern).DocumentRange.GetText(-1))
    }
    if ([PremiumCheck]::GetForegroundWindow() -ne $notepad.MainWindowHandle -or (DocumentText) -ne '') { throw "Le document de test n’est pas vide et au premier plan." }
    $shell.SendKeys($keys)
    if ($CancelProgressive) {
        $null = Await { if (DocumentText) { $true } } 8
        $shell.SendKeys('{ESC}')
        Start-Sleep -Milliseconds 400
        $partial = DocumentText
        Start-Sleep -Milliseconds 1900
        if (!$partial -or $partial -ceq (SameText $answer) -or (DocumentText) -cne $partial) {
            throw "Échap n’a pas interrompu l’insertion progressive."
        }
        'PASS Échap interrompt la frappe progressive dans le Bloc-notes'
        return
    }
    $null = Await { if ((DocumentText) -ceq (SameText $answer)) { $true } } 8
    'PASS Insertion après confirmation dans le Bloc-notes'
    if ([PremiumCheck]::GetForegroundWindow() -ne $notepad.MainWindowHandle) { throw 'Le focus a changé.' }
    $shell.SendKeys($keys)
    Start-Sleep -Milliseconds 600
    if ((DocumentText) -cne (SameText $answer)) { throw 'Le texte a été inséré deux fois.' }
    'PASS Une deuxième confirmation ne réinsère pas la réponse'
} finally {
    if ($notepad -and [PremiumCheck]::GetForegroundWindow() -eq $notepad.MainWindowHandle) {
        $notepad.Refresh()
        if ($notepad.MainWindowTitle.TrimStart('*').StartsWith([IO.Path]::GetFileName($document))) {
            $shell.SendKeys('^s')
            Start-Sleep -Milliseconds 250
            $shell.SendKeys('^w')
            Start-Sleep -Milliseconds 250
            Remove-Item -LiteralPath $document -ErrorAction SilentlyContinue
        }
    }
    # Dispose of the instance launched by this test, including its global shortcuts.
    if (!$app.HasExited) { Stop-Process -Id $app.Id; $app.WaitForExit() }
}
