@echo off
rem OGRENCI: Ogretmenin IP adresi degistiyse eslestirmeyi koruyarak yeni adrese gecer.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\senkron-komut.ps1" ogrenci-sunucu-degistir %*
if errorlevel 1 pause
