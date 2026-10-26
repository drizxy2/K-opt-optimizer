@echo off
setlocal

set "SOURCE_DIR=%~dp0timer-service"
set "SERVICE_HOME=%ProgramFiles%\K-OPT\TimerService"
set "SERVICE_EXE=%SERVICE_HOME%\KOpt.TimerService.exe"
if not exist "%SOURCE_DIR%\KOpt.TimerService.exe" (
  echo K-OPT Timer Service was not found at "%SOURCE_DIR%".
  exit /b 1
)

sc.exe query KOptTimerResolution >nul 2>nul
if not errorlevel 1 (
  echo K-OPT Timer Resolution service is already installed.
  exit /b 1
)

if not exist "%SERVICE_HOME%" mkdir "%SERVICE_HOME%"
xcopy /E /I /Y "%SOURCE_DIR%\*" "%SERVICE_HOME%\" >nul
if errorlevel 2 exit /b %errorlevel%
if not exist "%ProgramData%\KOpt\TimerService" mkdir "%ProgramData%\KOpt\TimerService"
icacls "%ProgramData%\KOpt\TimerService" /grant "*S-1-5-19:(OI)(CI)M" >nul
if errorlevel 1 (
  rmdir /s /q "%SERVICE_HOME%"
  exit /b 1
)

sc.exe create KOptTimerResolution binPath= "\"%SERVICE_EXE%\"" start= auto obj= "NT AUTHORITY\LocalService" DisplayName= "K-OPT Timer Resolution"
if errorlevel 1 (
  rmdir /s /q "%SERVICE_HOME%"
  exit /b %errorlevel%
)
sc.exe description KOptTimerResolution "Holds the user-requested K-OPT timer-resolution setting."
if errorlevel 1 (
  sc.exe delete KOptTimerResolution >nul
  rmdir /s /q "%SERVICE_HOME%"
  icacls "%ProgramData%\KOpt\TimerService" /remove "*S-1-5-19" >nul
  exit /b 1
)
sc.exe failure KOptTimerResolution reset= 86400 actions= restart/5000/restart/10000/restart/30000
if errorlevel 1 (
  sc.exe delete KOptTimerResolution >nul
  rmdir /s /q "%SERVICE_HOME%"
  icacls "%ProgramData%\KOpt\TimerService" /remove "*S-1-5-19" >nul
  exit /b 1
)
sc.exe start KOptTimerResolution
if errorlevel 1 (
  sc.exe delete KOptTimerResolution >nul
  rmdir /s /q "%SERVICE_HOME%"
  icacls "%ProgramData%\KOpt\TimerService" /remove "*S-1-5-19" >nul
  exit /b 1
)

echo K-OPT Timer Resolution service installed and started.
