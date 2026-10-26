@echo off
setlocal EnableExtensions

set "ROOT=%~dp0.."
set "DESKTOP_PROJECT=%ROOT%\desktop\KOpt.Desktop\KOpt.Desktop.csproj"
set "API_PROJECT=%ROOT%\backend\KOpt.Api\KOpt.Api.csproj"
set "TIMER_SERVICE_PROJECT=%ROOT%\backend\KOpt.TimerService\KOpt.TimerService.csproj"
set "INSTALLER_PROJECT=%ROOT%\installer\KOpt.Installer\KOpt.Installer.wixproj"
set "PUBLISH_DIR=%ROOT%\desktop\KOpt.Desktop\bin\Release\net10.0-windows\win-x64\publish"
set "BACKEND_DIR=%PUBLISH_DIR%\backend"
set "TIMER_SERVICE_DIR=%PUBLISH_DIR%\timer-service"
set "RELEASE_ROOT=%ROOT%\releases"
set "PACKAGE_MODE=release"
set "PACKAGE_NAME=kopt-win-x64"
if not defined KOPT_PRODUCT_VERSION set "KOPT_PRODUCT_VERSION=1.0.7"

if /I "%~1"=="debug" goto debugPackage
if /I "%~1"=="test" goto testPackage
if /I "%~1"=="msi" goto msiPackage
if /I "%~1"=="msi-test" goto msiTestPackage
if not "%~1"=="" goto usage
goto packageReady

:debugPackage
set "PACKAGE_MODE=debug"
set "PACKAGE_NAME=kopt-win-x64-debug"
goto packageReady

:testPackage
set "PACKAGE_MODE=test"
set "PACKAGE_NAME=1.1.0 - build 01 - Tweaks e layout responsivo"
set "PACKAGE_OUTPUT_ROOT=%RELEASE_ROOT%\K-OPT\test"
goto packageReady

:msiPackage
set "PACKAGE_MODE=msi"
set "PACKAGE_NAME=kopt-msi-x64"
goto packageReady

:msiTestPackage
set "PACKAGE_MODE=msi-test"
set "PACKAGE_NAME=kopt-msi-test-x64"
set "MSI_FILE=%RELEASE_ROOT%\K-OPT\test\KOpt-Test-Setup-x64.msi"

:packageReady
if not defined PACKAGE_OUTPUT_ROOT set "PACKAGE_OUTPUT_ROOT=%RELEASE_ROOT%"
set "STAGE_DIR=%TEMP%\KOptRelease-%PACKAGE_NAME%"
set "PACKAGE_DIR=%PACKAGE_OUTPUT_ROOT%\%PACKAGE_NAME%"
set "PACKAGE_ZIP=%PACKAGE_OUTPUT_ROOT%\%PACKAGE_NAME%.zip"
if not defined MSI_FILE set "MSI_FILE=%RELEASE_ROOT%\%KOPT_PRODUCT_VERSION%\KOpt-Setup-x64.msi"

dotnet publish "%DESKTOP_PROJECT%" -p:PublishProfile=win-x64
if errorlevel 1 exit /b %errorlevel%

if exist "%BACKEND_DIR%" rmdir /s /q "%BACKEND_DIR%"
dotnet publish "%API_PROJECT%" -c Release -r win-x64 --self-contained true -o "%BACKEND_DIR%"
if errorlevel 1 exit /b %errorlevel%
if exist "%TIMER_SERVICE_DIR%" rmdir /s /q "%TIMER_SERVICE_DIR%"
dotnet publish "%TIMER_SERVICE_PROJECT%" -c Release -r win-x64 --self-contained true -o "%TIMER_SERVICE_DIR%"
if errorlevel 1 exit /b %errorlevel%

if not exist "%PUBLISH_DIR%\KOpt.Desktop.exe" goto incomplete
if not exist "%PUBLISH_DIR%\web\index.html" goto incomplete
if not exist "%BACKEND_DIR%\KOpt.Api.exe" goto incomplete
if not exist "%BACKEND_DIR%\coreclr.dll" goto incomplete
if not exist "%TIMER_SERVICE_DIR%\KOpt.TimerService.exe" goto incomplete

if not exist "%RELEASE_ROOT%" mkdir "%RELEASE_ROOT%"
if exist "%STAGE_DIR%" rmdir /s /q "%STAGE_DIR%"
mkdir "%STAGE_DIR%"
xcopy /E /I /Y "%PUBLISH_DIR%\*" "%STAGE_DIR%\" >nul
if errorlevel 2 exit /b %errorlevel%
xcopy /E /I /Y "%BACKEND_DIR%\*" "%STAGE_DIR%\backend\" >nul
if errorlevel 2 exit /b %errorlevel%
xcopy /E /I /Y "%TIMER_SERVICE_DIR%\*" "%STAGE_DIR%\timer-service\" >nul
if errorlevel 2 exit /b %errorlevel%
copy /Y "%ROOT%\scripts\install-timer-service.cmd" "%STAGE_DIR%\install-timer-service.cmd" >nul
if errorlevel 1 exit /b %errorlevel%
copy /Y "%ROOT%\scripts\uninstall-timer-service.cmd" "%STAGE_DIR%\uninstall-timer-service.cmd" >nul
if errorlevel 1 exit /b %errorlevel%
copy /Y "%ROOT%\LICENSE" "%STAGE_DIR%\LICENSE.txt" >nul
if errorlevel 1 exit /b %errorlevel%

if exist "%STAGE_DIR%\backend\appsettings.Development.json" del /f /q "%STAGE_DIR%\backend\appsettings.Development.json"

if /I "%PACKAGE_MODE%"=="debug" goto debugArchive
if /I "%PACKAGE_MODE%"=="test" goto debugArchive

pushd "%ROOT%"
call npm ci --ignore-scripts --no-audit --no-fund
if errorlevel 1 (
  popd
  exit /b 1
)
call npm run build:release-assets -- "%STAGE_DIR%\web"
if errorlevel 1 (
  popd
  exit /b 1
)
popd

powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%\scripts\obfuscate-release.ps1" -PublishRoot "%STAGE_DIR%"
if errorlevel 1 exit /b %errorlevel%

if /I "%PACKAGE_MODE%"=="msi" goto buildMsi
if /I "%PACKAGE_MODE%"=="msi-test" goto buildTestMsi
goto releaseArchive

:debugArchive
if /I "%PACKAGE_MODE%"=="debug" goto writeDebugReadme
if /I "%PACKAGE_MODE%"=="test" goto writeTestReadme
goto usage

:writeDebugReadme
(
  echo K-OPT - pacote privado de diagnostico Windows x64
  echo.
  echo Compilacao Release sem ofuscacao para facilitar a analise de falhas,
  echo com logs locais sob demanda e simbolos PDB; nao e um Debug conectado.
  echo Leia INSTRUCOES-TESTE.txt antes de usar.
  echo.
  echo Requer Windows x64 e Microsoft Edge WebView2 Evergreen Runtime.
  echo Extraia o ZIP completo e execute KOpt.Desktop.exe.
  echo O temporizador persistente e opcional: execute install-timer-service.cmd
  echo como Administrador para instalar o servico Windows separado.
  echo.
  echo O pacote nao tem assinatura digital. Teste privado; os logs sao locais,
  echo criados somente apos erro e nao incluem dados pessoais intencionais.
  echo Revise-os antes de compartilhar, sempre em privado.
) > "%STAGE_DIR%\README.txt"
goto copyTestInstructions

:writeTestReadme
(
  echo K-OPT 1.1.0 - build 01 - Tweaks e layout responsivo
  echo.
  echo Compilacao Release para teste funcional, sem ofuscacao.
  echo Incrementos: fluxo de aplicacao de tweaks e layout responsivo da aba Tweaks.
  echo Leia INSTRUCOES-TESTE.txt e registre os resultados no modelo fornecido.
  echo.
  echo Requer Windows x64 e Microsoft Edge WebView2 Evergreen Runtime.
  echo Extraia o ZIP completo e execute KOpt.Desktop.exe.
  echo O temporizador persistente e opcional: execute install-timer-service.cmd
  echo como Administrador para instalar o servico Windows separado.
  echo.
  echo O pacote nao tem assinatura digital. Teste privado; nao compartilhe
  echo logs sem consentimento nem publique informacoes pessoais.
) > "%STAGE_DIR%\README.txt"

:copyTestInstructions
copy /Y "%ROOT%\scripts\external-test-instructions.txt" "%STAGE_DIR%\INSTRUCOES-TESTE.txt" >nul
if errorlevel 1 exit /b %errorlevel%
copy /Y "%ROOT%\scripts\external-test-report-template.txt" "%STAGE_DIR%\MODELO-RELATORIO-TESTE.txt" >nul
if errorlevel 1 exit /b %errorlevel%
goto zipPackage

:releaseArchive
(
  echo K-OPT Windows x64 release package
  echo.
  echo This package contains the protected self-contained host, backend sidecar,
  echo and minified web assets needed to run K-OPT locally on Windows.
  echo.
  echo Usage:
  echo   1. Install the Microsoft Edge WebView2 Evergreen runtime if it is not present.
  echo   2. Launch KOpt.Desktop.exe from this folder.
  echo   3. Optional: run install-timer-service.cmd as Administrator to enable
  echo      the persistent timer-resolution switch. Use the uninstall script to remove it.
  echo.
  echo This is a portable release artifact, not a signed installer.
) > "%STAGE_DIR%\README.txt"

if exist "%PACKAGE_DIR%" rmdir /s /q "%PACKAGE_DIR%"
mkdir "%PACKAGE_DIR%"
xcopy /E /I /Y "%STAGE_DIR%\*" "%PACKAGE_DIR%\" >nul
if errorlevel 2 exit /b %errorlevel%
goto zipPackage

:zipPackage
if /I "%PACKAGE_MODE%"=="debug" goto copyStageToPackage
if /I "%PACKAGE_MODE%"=="test" goto copyStageToPackage
goto createZip

:copyStageToPackage
if exist "%PACKAGE_DIR%" rmdir /s /q "%PACKAGE_DIR%"
if not exist "%PACKAGE_OUTPUT_ROOT%" mkdir "%PACKAGE_OUTPUT_ROOT%"
mkdir "%PACKAGE_DIR%"
xcopy /E /I /Y "%STAGE_DIR%\*" "%PACKAGE_DIR%\" >nul
if errorlevel 2 exit /b %errorlevel%

:createZip
if exist "%PACKAGE_ZIP%" del /f /q "%PACKAGE_ZIP%"
where tar >nul 2>nul
if not errorlevel 1 (
  tar -a -cf "%PACKAGE_ZIP%" -C "%PACKAGE_OUTPUT_ROOT%" "%PACKAGE_NAME%"
) else (
  powershell -NoProfile -ExecutionPolicy Bypass -Command "Add-Type -AssemblyName System.IO.Compression.FileSystem; [System.IO.Compression.ZipFile]::CreateFromDirectory('%PACKAGE_DIR%', '%PACKAGE_ZIP%')"
)
if errorlevel 1 exit /b %errorlevel%

if exist "%STAGE_DIR%" rmdir /s /q "%STAGE_DIR%"
echo Self-contained publish validated: %PUBLISH_DIR%
echo Portable package created: %PACKAGE_ZIP%
exit /b 0

:buildMsi
if exist "%MSI_FILE%" del /f /q "%MSI_FILE%"
dotnet build "%INSTALLER_PROJECT%" -c Release -p:PublishDir="%STAGE_DIR%" -p:ProductVersion=%KOPT_PRODUCT_VERSION%
if errorlevel 1 exit /b %errorlevel%

set "BUILT_MSI=%ROOT%\installer\KOpt.Installer\bin\x64\Release\KOpt-Setup-x64.msi"
if not exist "%BUILT_MSI%" goto incompleteMsi
if not exist "%RELEASE_ROOT%\%KOPT_PRODUCT_VERSION%" mkdir "%RELEASE_ROOT%\%KOPT_PRODUCT_VERSION%"
copy /Y "%BUILT_MSI%" "%MSI_FILE%" >nul
if errorlevel 1 exit /b %errorlevel%

if exist "%STAGE_DIR%" rmdir /s /q "%STAGE_DIR%"
echo Self-contained publish validated: %PUBLISH_DIR%
echo Windows Installer package created: %MSI_FILE%
exit /b 0

:buildTestMsi
if exist "%MSI_FILE%" del /f /q "%MSI_FILE%"
dotnet build "%INSTALLER_PROJECT%" -c Release -p:PublishDir="%STAGE_DIR%" -p:ProductVersion=%KOPT_PRODUCT_VERSION% -p:TestInstaller=true
if errorlevel 1 exit /b %errorlevel%

set "BUILT_MSI=%ROOT%\installer\KOpt.Installer\bin\x64\Release\KOpt-Test-Setup-x64.msi"
if not exist "%BUILT_MSI%" goto incompleteMsi
for %%I in ("%MSI_FILE%") do if not exist "%%~dpI" mkdir "%%~dpI"
copy /Y "%BUILT_MSI%" "%MSI_FILE%" >nul
if errorlevel 1 exit /b %errorlevel%

if exist "%STAGE_DIR%" rmdir /s /q "%STAGE_DIR%"
echo Isolated test MSI created: %MSI_FILE%
exit /b 0

:usage
echo Usage: %~nx0 [debug^|test^|msi^|msi-test] 1>&2
exit /b 2

:incomplete
echo ERROR: self-contained publish is missing required files. 1>&2
exit /b 1

:incompleteMsi
echo ERROR: the MSI build did not produce the expected installer. 1>&2
exit /b 1
