@echo off
rem OGRENCI: Hizmet, eslestirme, aktif mod ve Tray durumunu gosterir.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\senkron-komut.ps1" ogrenci-durum %*
if errorlevel 1 pause
