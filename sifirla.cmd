@echo off
rem HERKES: Senkron verilerini sifirlar (kurulum kalir). Once onizleme icin: sifirla onizle
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\senkron-komut.ps1" sifirla %*
if errorlevel 1 pause
