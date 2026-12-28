@echo off
cd /d "%~dp0"
start "" pythonw.exe -I -B "%~dp0server.py"
