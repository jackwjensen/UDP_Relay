@echo off
setlocal
rem *** Install the UDP Relay Service. Run elevated, from the folder containing the exe.
rem ***
rem *** The service runs as its own low-privilege virtual account (NT SERVICE\UDP_Relay_Service),
rem *** not LocalSystem. Install it in a folder that ordinary users cannot write to, such as
rem *** "C:\Program Files\UDP Relay": anyone who can replace the exe or edit the settings file
rem *** controls what the service runs and where it forwards traffic.

net session >nul 2>&1
if errorlevel 1 (
    echo This script must be run from an elevated command prompt.
    pause
    exit /b 1
)

set "SERVICE_NAME=UDP_Relay_Service"
set "SERVICE_DIR=%~dp0"
set "SERVICE_EXE=%~dp0UDP_Relay_Service.exe"

rem Not under Program Files? Warn, because the folder's own permissions then decide who controls
rem the service. (goto instead of a ( ) block: a path such as "Program Files (x86)" would end it.)
call set "STRIPPED=%%SERVICE_DIR:%ProgramFiles%\=%%"
if /i not "%STRIPPED%"=="%SERVICE_DIR%" goto :folder_ok
echo WARNING: "%SERVICE_DIR%" is not under "%ProgramFiles%".
echo Make sure ordinary users cannot write to this folder before installing.
choice /m "Install from this folder anyway"
if errorlevel 2 exit /b 1
:folder_ok

rem The escaped inner quotes store a quoted binPath, so a path with spaces cannot be hijacked.
sc create "%SERVICE_NAME%" binPath= "\"%SERVICE_EXE%\"" start= auto obj= "NT SERVICE\%SERVICE_NAME%" DisplayName= "UDP Relay Service"
if errorlevel 1 (
    echo sc create failed.
    pause
    exit /b 1
)
sc description "%SERVICE_NAME%" "Relays UDP broadcast/unicast packets between a local network and a remote endpoint."

rem Restart after a crash or a failed exit (the service exits with a non-zero code when a relay direction dies).
sc failure "%SERVICE_NAME%" reset= 86400 actions= restart/5000/restart/5000/restart/60000
sc failureflag "%SERVICE_NAME%" 1

rem The virtual account may write its rolling log files, and nothing else in the install folder.
if not exist "%SERVICE_DIR%Logs" mkdir "%SERVICE_DIR%Logs"
icacls "%SERVICE_DIR%Logs" /grant "NT SERVICE\%SERVICE_NAME%:(OI)(CI)M" >nul

rem Register the Event Log source now, while elevated: the virtual account cannot create it.
powershell -NoProfile -Command "if (-not [System.Diagnostics.EventLog]::SourceExists('%SERVICE_NAME%')) { New-EventLog -LogName Application -Source '%SERVICE_NAME%' }"

echo Done. Start it with ServiceStart.bat (or: sc start %SERVICE_NAME%).
pause
