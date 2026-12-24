@echo off
rem owltwin: the screen a controller draws itself, built for a web page with Emscripten (docs/ARCHITECTURE.md 11.3) -
rem twin.c with the firmware's owl_built, owl_screen, owl_gfx and owl_proto's node, as they are - into
rem server\web\twin (owltwin.js, owltwin.wasm), where the panel's Displays page finds it
rem   BUILD.BAT      Emscripten from C:\emsdk, or set EMSDK=path
rem the flags are in emcc.args, build.sh takes the same file
rem Exit code: 0 built, 1 the build failed, 9 no Emscripten here.
setlocal enabledelayedexpansion
if "%EMSDK%"=="" set EMSDK=C:\emsdk
if not exist "%EMSDK%\upstream\emscripten\emcc.exe" (
  echo Emscripten not found in %EMSDK%
  exit /b 9
)
rem its own python and settings, not whatever else is on this PC
set "PATH=%EMSDK%\upstream\emscripten;%PATH%"
set "EM_CONFIG=%EMSDK%\.emscripten"
for /d %%P in ("%EMSDK%\python\*") do set "EMSDK_PYTHON=%%P\python.exe"
cd /d "%~dp0"
set C=../components
set SRC=twin.c %C%/owl_built/owl_built.c
set SRC=%SRC% %C%/owl_screen/screen.c %C%/owl_screen/tiles.c %C%/owl_screen/look.c %C%/owl_screen/type.c
set SRC=%SRC% %C%/owl_screen/hud.c %C%/owl_screen/plot.c %C%/owl_screen/words.c
set SRC=%SRC% %C%/owl_gfx/gfx.c %C%/owl_gfx/font.c
for %%F in (..\components\owl_gfx\fonts\*.c) do set "SRC=!SRC! %C%/owl_gfx/fonts/%%~nxF"
set SRC=%SRC% %C%/owl_proto/owl_wire.c %C%/owl_proto/owl_crc.c %C%/owl_proto/owl_wiring.c %C%/owl_proto/owl_values.c
set SRC=%SRC% %C%/owl_proto/owl_node.c %C%/owl_proto/owl_catalog.c %C%/owl_proto/owl_catalog_find.c
set OUT=..\..\server\web\twin
if not exist %OUT% mkdir %OUT%
call emcc @emcc.args %SRC% -o %OUT%\owltwin.js
if errorlevel 1 (
  echo the twin did not build
  exit /b 1
)
echo built server\web\twin\owltwin.js and owltwin.wasm
exit /b 0
