@echo off
rem Builds the OWLOS firmware with ESP-IDF 5.5, one firmware for every board of a chip (firmware/README.md).
rem   BUILD.BAT                 for the ESP32
rem   BUILD.BAT esp32s3         for another chip: esp32 esp32s2 esp32s3 esp32c3 esp32c6
rem   BUILD.BAT all             for every chip, one after another
rem   BUILD.BAT esp32 COM5      build, write it to the board on COM5, then show its log (Ctrl+] ends it)
rem Each chip has its own build folder and sdkconfig (build_esp32 ...), so another chip rebuilds nothing.
rem A build that comes right is copied for the panel to flash: server/web/firmware/CHIP/, with manifest.json.
setlocal
set CHIP=%~1
set PORT=%~2
if /i "%CHIP:~0,3%"=="COM" (
  set PORT=%CHIP%
  set CHIP=
)
if "%CHIP%"=="" set CHIP=esp32
if /i "%CHIP%"=="all" (
  for %%C in (esp32 esp32s2 esp32s3 esp32c3 esp32c6) do (
    call "%~f0" %%C
    if errorlevel 1 exit /b 1
  )
  echo every chip built
  exit /b 0
)
set KNOWN=
for %%C in (esp32 esp32s2 esp32s3 esp32c3 esp32c6) do if /i "%CHIP%"=="%%C" set KNOWN=1
if "%KNOWN%"=="" (
  echo unknown chip %CHIP%, pick one of: esp32 esp32s2 esp32s3 esp32c3 esp32c6 all
  exit /b 1
)
set BDIR=build_%CHIP%

if "%IDF_PATH%"=="" set "IDF_PATH=%USERPROFILE%\esp\v5.5\esp-idf"
if "%IDF_TOOLS_PATH%"=="" set "IDF_TOOLS_PATH=%USERPROFILE%\.espressif"
if not exist "%IDF_PATH%\export.bat" (
  echo ESP-IDF not found at %IDF_PATH%: install ESP-IDF 5.5 there, or set IDF_PATH
  exit /b 1
)
rem the IDF's Python environment was made with the IDF's own Python, so that one goes first on PATH
for /d %%P in ("%IDF_TOOLS_PATH%\tools\idf-python\*") do set "PATH=%%P;%PATH%"
call "%IDF_PATH%\export.bat" >nul
if errorlevel 1 exit /b 1
cd /d "%~dp0"
rem a build folder made where the project used to be (moved or copied) keeps the old path in its
rem CMake cache, and CMake refuses it: such a folder is started fresh
set "HERE=%~dp0"
set "HERE=%HERE:\=/%"
if exist "%BDIR%\CMakeCache.txt" (
  findstr /i /c:"CMAKE_HOME_DIRECTORY:INTERNAL=%HERE:~0,-1%" "%BDIR%\CMakeCache.txt" >nul
  if errorlevel 1 (
    echo %BDIR% was made in another folder, starting it fresh
    rmdir /s /q "%BDIR%"
  )
)
set ARGS=-B %BDIR% "-DSDKCONFIG=%~dp0%BDIR%\sdkconfig" -DIDF_TARGET=%CHIP%
rem a build that fails must not leave the last one behind, to be copied and flashed as if it were new.
rem ninja knows the image by its stamp, not by the file: without the stamp it makes the image again
rem from the program, so a build with nothing changed comes right too
if exist "%BDIR%\owlos.bin" del "%BDIR%\owlos.bin"
if exist "%BDIR%\.bin_timestamp" del "%BDIR%\.bin_timestamp"
idf.py %ARGS% build
if errorlevel 1 (
  echo the build for %CHIP% did not come right
  exit /b 1
)
dotnet run --project "%~dp0..\server\tools\FirmwarePack" -- %CHIP% "%~dp0%BDIR%"
if errorlevel 1 exit /b 1
if not "%PORT%"=="" idf.py %ARGS% -p %PORT% flash monitor
