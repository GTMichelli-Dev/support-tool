@echo off
rem Double-click to remove support-tool (your key is kept).
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%LOCALAPPDATA%\Programs\SupportTool\install.ps1" -Uninstall
echo.
pause
