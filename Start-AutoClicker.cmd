@echo off
rem Doppelklick: baut Advanced Auto Clicker bei Bedarf und startet ihn.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build\start.ps1" %*
if errorlevel 1 pause
