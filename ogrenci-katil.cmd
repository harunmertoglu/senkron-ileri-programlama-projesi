@echo off
rem OGRENCI: Agent + Tray kurar ve panele eslestirir. Kullanim: ogrenci-katil [ADRES KOD PARMAK-IZI]
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\senkron-komut.ps1" ogrenci-katil %*
if errorlevel 1 pause
