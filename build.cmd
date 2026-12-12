@echo off
setlocal
pushd "%~dp0" || exit /b 1
if not exist "work\build-tmp" mkdir "work\build-tmp"
set "TEMP=%CD%\work\build-tmp"
set "TMP=%TEMP%"
set "DOTNET_CLI_HOME=%TEMP%"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
dotnet publish Premium\QuickType.Premium.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o work\premium-release
if errorlevel 1 (
  popd
  exit /b 1
)
copy /Y "work\premium-release\ChatGPT-QuickType.exe" "ChatGPT-QuickType.exe" >nul
set "result=%errorlevel%"
popd
exit /b %result%
