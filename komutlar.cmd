@echo off
rem Tum Senkron gosterim komutlarini listeler.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\senkron-komut.ps1" komutlar %*
if errorlevel 1 pause
