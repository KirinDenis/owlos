@echo off
REM OWLOS - start the server for development and open its page.
REM   RUN.BAT          on port 8845: the site over TCP, the controllers' UDP on the same number
REM   RUN.BAT 8846     on another port
REM Needs the .NET 9 SDK. Ctrl+C stops it.
REM Everything the server needs is said here, explicitly - it searches for nothing:
REM   the environment  Development (Owlos.Server\appsettings.Development.json over appsettings.json)
REM   the site's pages Site:Web = the web\ folder beside this file
REM   its files        Data:Dir = the data\ folder beside this file
REM   the firmware     Firmware:Sources = the firmware\ folder of the repository, which the server builds
REM                    with ESP-IDF 5.5 where firmware\BUILD.BAT finds it
REM   the secrets      the user-secrets, outside the repository (tools\secrets.ps1 makes what is missing)
REM   the database     the portable PostgreSQL in .pgdev\ (DB.BAT start), started here
cd /d %~dp0
set PORT=%1
if "%PORT%"=="" set PORT=8845
call "%~dp0DB.BAT" start
if errorlevel 1 (
  echo The database did not start - the server needs it. See DB.BAT.
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\secrets.ps1" ensure
start "" http://localhost:%PORT%/
dotnet run --project Owlos.Server -c Release -- --environment Development --urls http://localhost:%PORT% --Site:Url http://localhost:%PORT% --Boards:Port %PORT% --Site:Web "%~dp0web" --Data:Dir "%~dp0data" --Firmware:Sources "%~dp0..\firmware"
