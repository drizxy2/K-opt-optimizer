@echo off
setlocal

sc.exe stop KOptTimerResolution >nul 2>nul
sc.exe delete KOptTimerResolution
if errorlevel 1 (
  echo Could not remove K-OPT Timer Resolution. Run this script as Administrator.
  exit /b %errorlevel%
)
timeout /t 2 /nobreak >nul
rmdir /s /q "%ProgramFiles%\K-OPT\TimerService"
del /f /q "%ProgramData%\KOpt\TimerService\timer-resolution.json" >nul 2>nul
icacls "%ProgramData%\KOpt\TimerService" /remove "*S-1-5-19" >nul 2>nul
rmdir "%ProgramData%\KOpt\TimerService" >nul 2>nul

echo K-OPT Timer Resolution service removed.
