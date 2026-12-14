@echo off
rem OGRENCI: git pull sonrasi Agent + Tray'i yeniden kurar, eslestirme korunur.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\senkron-komut.ps1" ogrenci-guncelle %*
if errorlevel 1 pause
