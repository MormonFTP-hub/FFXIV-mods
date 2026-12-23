@echo off
rem Opens the Metal Gear Solid watch page in your browser.
cd /d "%~dp0"
where pythonw >nul 2>nul
if %errorlevel%==0 (
  start "" pythonw "%~dp0serve.py"
) else (
  start "Metal Gear Solid" /min python "%~dp0serve.py"
)
