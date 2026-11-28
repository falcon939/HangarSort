@echo off
setlocal enabledelayedexpansion

:: Ensure we are in the script's directory
cd /d "%~dp0"

set "RELEASE_EXE=MsfsModOrganizer\bin\Release\net8.0-windows\HangarSort.exe"
set "DEBUG_EXE=MsfsModOrganizer\bin\Debug\net8.0-windows\HangarSort.exe"

:: If dotnet SDK is available, perform a fast incremental Release build so changes are always live
where dotnet >nul 2>nul
if %ERRORLEVEL% EQU 0 (
    dotnet build MsfsModOrganizer -c Release -v q --nologo
    if !ERRORLEVEL! EQU 0 (
        if exist "%RELEASE_EXE%" (
            start "" "%RELEASE_EXE%"
            exit /b 0
        )
    )
)

:: Fallback to existing prebuilt executables if dotnet SDK is not installed or build was skipped
if exist "%RELEASE_EXE%" (
    start "" "%RELEASE_EXE%"
    exit /b 0
)

if exist "%DEBUG_EXE%" (
    start "" "%DEBUG_EXE%"
    exit /b 0
)

echo [ERROR] Could not build or locate HangarSort.exe.
pause
exit /b 1
