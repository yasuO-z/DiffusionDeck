@echo off
setlocal
cd /d "%~dp0"
set "URL=%DIFFUSION_DECK_URL%"
if "%URL%"=="" set "URL=http://127.0.0.1:5050"

echo Starting DiffusionDeck on %URL% ...
"%~dp0app\DiffusionDeck.Web.exe" --urls "%URL%" --open-browser %*
if errorlevel 1 (
    echo.
    echo DiffusionDeck exited with an error.
    pause
)
