@echo off
REM The development database (a portable PostgreSQL in .pgdev\, no service).
REM   DB.BAT start | stop | status
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\db.ps1" %*
