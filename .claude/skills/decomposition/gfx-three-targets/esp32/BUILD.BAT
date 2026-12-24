@echo off
rem the scene on a board, built with ESP-IDF 5.5
rem   BUILD.BAT                         the aquarium for the 2.8" CYD (ESP32-2432S028R)
rem   BUILD.BAT cyd35                   the aquarium for the 3.5" CYD (ESP32-3248S035R)
rem   BUILD.BAT round                   the aquarium for the round 1.28" CrowPanel (ESP32-C3)
rem   BUILD.BAT cyd28 basics            the first scene
rem   BUILD.BAT cyd28 aquarium COM5     built, flashed to COM5, its log shown (Ctrl+] leaves it)
rem each board and scene gets a build folder of its own, build\<board>-<scene>
rem ESP-IDF from %USERPROFILE%\esp\v5.5\esp-idf, or set IDF_PATH to where it is
setlocal
cd /d "%~dp0"
set BOARD=%~1
set SCENE=%~2
set PORT=%~3
if "%BOARD%"=="" set BOARD=cyd28
if "%SCENE%"=="" set SCENE=aquarium
set TARGET=
if /i "%BOARD%"=="cyd28" set TARGET=esp32
if /i "%BOARD%"=="cyd35" set TARGET=esp32
if /i "%BOARD%"=="round" set TARGET=esp32c3
if "%TARGET%"=="" (
  echo no board %BOARD%: pick cyd28, cyd35 or round
  exit /b 1
)
if not exist "..\%SCENE%\" (
  echo no scene %SCENE%: pick aquarium or basics
  exit /b 1
)
set BDIR=build\%BOARD%-%SCENE%

if "%IDF_PATH%"=="" set "IDF_PATH=%USERPROFILE%\esp\v5.5\esp-idf"
if "%IDF_TOOLS_PATH%"=="" set "IDF_TOOLS_PATH=%USERPROFILE%\.espressif"
if not exist "%IDF_PATH%\export.bat" (
  echo ESP-IDF not found at %IDF_PATH%
  exit /b 1
)
rem the IDF's own python first, not whatever else is on this PC
for /d %%P in ("%IDF_TOOLS_PATH%\tools\idf-python\*") do set "PATH=%%P;%PATH%"
call "%IDF_PATH%\export.bat" >nul
if errorlevel 1 exit /b 1
cd /d "%~dp0"
rem a build folder made where the project used to be (moved or copied) keeps the old path in its
rem CMake cache, and CMake refuses it: such a folder starts fresh
set "HERE=%~dp0"
set "HERE=%HERE:\=/%"
if exist "%BDIR%\CMakeCache.txt" (
  findstr /i /c:"CMAKE_HOME_DIRECTORY:INTERNAL=%HERE:~0,-1%" "%BDIR%\CMakeCache.txt" >nul
  if errorlevel 1 (
    echo %BDIR% was made in another folder, starting it fresh
    rmdir /s /q "%BDIR%"
  )
)
set ARGS=-B %BDIR% "-DSDKCONFIG=%~dp0%BDIR%\sdkconfig" -DIDF_TARGET=%TARGET% -DBOARD=%BOARD% -DSCENE=%SCENE%
if "%PORT%"=="" (
  idf.py %ARGS% build
) else (
  idf.py %ARGS% -p %PORT% build flash monitor
)
