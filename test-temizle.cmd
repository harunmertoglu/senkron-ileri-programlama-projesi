@echo off
rem HERKES: Test sonrasi Agent, Tray, veri klasoru ve 5443 kuralini siler.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\senkron-komut.ps1" test-temizle %*
if errorlevel 1 pause
