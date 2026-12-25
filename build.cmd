@echo off
rem Verifie les dependances, fixe la version, compile Cubane et CubaneCloud, puis commit, push et release GitHub.
rem Usage : build.cmd [build^|mineure^|majeure] [-SansPublier]     Details : docs\publier-une-version.md
setlocal
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\Publish-Release.ps1" %*
set "CODE=%ERRORLEVEL%"
rem Sans argument (double-clic), la fenetre reste ouverte pour lire le resultat.
if "%~1"=="" pause
exit /b %CODE%
