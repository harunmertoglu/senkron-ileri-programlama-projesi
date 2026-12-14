@echo off
rem OGRENCI ACIL: Ogretmen kapali olsa bile tum Senkron kisitlamalarini kaldirir.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\senkron-komut.ps1" internet-geri-ac %*
if errorlevel 1 pause
