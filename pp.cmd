@echo off
"%~dp0backend\.venv\Scripts\python.exe" -X utf8 "%~dp0backend\pixelpipe\cli.py" %*
exit /b %errorlevel%
