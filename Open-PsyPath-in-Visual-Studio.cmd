@echo off
setlocal

for %%I in ("%~dp0..\..\..\output") do set "PSYPATH_OUTPUT=%%~fI"
set "PSYPATH_ANDROID=%PSYPATH_OUTPUT%\android-tools"
set "PSYPATH_DOTNET=%LOCALAPPDATA%\Microsoft\dotnet"
if not exist "%PSYPATH_DOTNET%\sdk\9.0.320\Sdks\Microsoft.NET.Sdk" (
    echo PsyPath requires .NET SDK 9.0.320 with the maui-android workload.
    pause
    exit /b 1
)

set "DOTNET_ROOT=%PSYPATH_DOTNET%"
set "DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR=%PSYPATH_DOTNET%"
set "JAVA_HOME=%PSYPATH_ANDROID%\jdk"
set "ANDROID_HOME=%PSYPATH_ANDROID%\sdk"
set "ANDROID_SDK_ROOT=%ANDROID_HOME%"
set "ANDROID_USER_HOME=%PSYPATH_OUTPUT%\psypath\android-user"
set "ANDROID_EMULATOR_HOME=%ANDROID_USER_HOME%"
set "ANDROID_AVD_HOME=%ANDROID_USER_HOME%\avd"
set "AndroidSdkDirectory=%ANDROID_HOME%"
set "JavaSdkDirectory=%JAVA_HOME%"
set "PATH=%PSYPATH_DOTNET%;%ANDROID_HOME%\platform-tools;%PATH%"

if /i "%~1"=="emulator" goto emulator

set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
for /f "usebackq delims=" %%I in (`"%VSWHERE%" -latest -products Microsoft.VisualStudio.Product.Community -requires Microsoft.VisualStudio.Workload.NetCrossPlat -property productPath`) do set "PSYPATH_DEVENV=%%I"
if not defined PSYPATH_DEVENV (
    echo Visual Studio Community with the .NET MAUI workload was not found.
    pause
    exit /b 1
)

start "" "%PSYPATH_DEVENV%" "%~dp0PsyPath.sln"
exit /b

:emulator
if not exist "%ANDROID_AVD_HOME%\PsyPath_API_35.ini" (
    echo The PsyPath_API_35 virtual device is missing.
    pause
    exit /b 1
)

"%ANDROID_HOME%\emulator\emulator-check.exe" accel >nul
if errorlevel 1 (
    echo Enable Windows Hypervisor Platform and restart Windows to run this emulator.
    pause
    exit /b 1
)

start "" "%ANDROID_HOME%\emulator\emulator.exe" -avd PsyPath_API_35
