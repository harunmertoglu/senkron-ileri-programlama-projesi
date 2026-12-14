@echo off
rem OGRETMEN: Paneli hotspot IP adresinde baslatir. Kullanim: ogretmen-baslat [IP]
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\senkron-komut.ps1" ogretmen-baslat %*
if errorlevel 1 pause
