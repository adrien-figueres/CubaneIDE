@echo off
rem Compile toute la solution, publie le serveur dans dist\CubaneRemote, puis le lance dans cette console.
rem La compilation passe par un bureau invisible ; sa sortie s'affiche a la fin de chaque etape.
setlocal
set "HIDDEN=powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-HiddenDesktop.ps1"
set "SERVER=%~dp0dist\CubaneRemote\Cubane.Remote.exe"
pushd "%~dp0" || exit /b 1

echo [1/3] Compilation de la solution...
%HIDDEN% dotnet build Cubane.slnx --nologo
if errorlevel 1 goto failed

rem Un serveur deja lance depuis ce dossier verrouille ses fichiers. Les autres installations ne sont pas touchees.
powershell -NoProfile -Command "Get-Process Cubane.Remote -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $env:SERVER } | ForEach-Object { 'Arret du serveur precedent...'; Stop-Process -InputObject $_ -Force; $_.WaitForExit() }; exit 0"

echo [2/3] Publication de Cubane Remote...
%HIDDEN% dotnet publish src/Cubane.Remote --configuration Release --runtime win-x64 --self-contained false --output dist/CubaneRemote --nologo
if errorlevel 1 goto failed

echo [3/3] Serveur : http://127.0.0.1:8765 (Ctrl+C pour arreter)
"%SERVER%"
set "CODE=%ERRORLEVEL%"
popd
exit /b %CODE%

:failed
set "CODE=%ERRORLEVEL%"
popd
echo Echec, code %CODE%. Le serveur n'a pas ete lance.
exit /b %CODE%
