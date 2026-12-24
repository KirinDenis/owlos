@echo off
rem the scenes in a web page: core\ and each scene built for WebAssembly with Emscripten
rem   BUILD.BAT            both scenes at 320x240: basics.js/.wasm and aquarium.js/.wasm here
rem   BUILD.BAT 480 320    another screen size
rem Emscripten from C:\emsdk, or set EMSDK to where it is. then serve this folder over http
rem (any static web server) and open index.html: a page opened as a file cannot load the wasm
setlocal enabledelayedexpansion
cd /d "%~dp0"
set W=%~1
set H=%~2
if "%W%"=="" set W=320
if "%H%"=="" set H=240
if "%EMSDK%"=="" set EMSDK=C:\emsdk
if not exist "%EMSDK%\upstream\emscripten\emcc.bat" if not exist "%EMSDK%\upstream\emscripten\emcc.exe" (
  echo Emscripten not found in %EMSDK%
  exit /b 1
)
rem its own python and settings, not whatever else is on this PC
set "PATH=%EMSDK%\upstream\emscripten;%PATH%"
set "EM_CONFIG=%EMSDK%\.emscripten"
for /d %%P in ("%EMSDK%\python\*") do set "EMSDK_PYTHON=%%P\python.exe"
call :one basics Basics || exit /b 1
call :one aquarium Aquarium || exit /b 1
echo built basics.js and aquarium.js, %W%x%H%
exit /b 0

:one
set SRC=
for %%f in (..\%1\*.c) do set SRC=!SRC! %%f
call emcc -O2 -I../core -DGFX_W=%W% -DGFX_H=%H% main.c ../core/gfx.c ../core/micro.c !SRC! ^
  -sMODULARIZE=1 -sEXPORT_NAME=%2 -sENVIRONMENT=web ^
  -sEXPORTED_FUNCTIONS=_web_init,_web_frame,_web_touch,_web_width,_web_height ^
  -sEXPORTED_RUNTIME_METHODS=HEAPU8 -o %1.js
exit /b %errorlevel%
