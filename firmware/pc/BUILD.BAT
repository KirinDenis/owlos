@echo off
rem The OWLOS protocol's C and the screens' on this PC, with Visual Studio 2022's compiler:
rem   BUILD.BAT            builds owltest.exe, owlpc.exe and owlpreview.exe in pc\build,
rem                        runs owltest and owlpreview (its pictures in pc\build\shots)
rem   BUILD.BAT run FILE   then runs owlpc.exe against the server its setup line names
rem                        (FILE holds the line: owl1 <host> <port> <id> <secret>)
rem owlpc is a controller on the PC: the same owl_proto the boards run, made-up devices; with
rem --screen it draws a display itself, as a firmware built with that screen does (owl_built).
rem owlpreview draws what a controller draws on its own screen, with the boards' owl_gfx.
rem Exit code: 0 built and checked, 1 a build or a check failed, 9 no compiler here.
setlocal
set VCVARS=C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat
if not exist "%VCVARS%" (
  echo Visual Studio 2022 C++ tools not found: %VCVARS%
  exit /b 9
)
call "%VCVARS%" >nul
cd /d "%~dp0"
if not exist build mkdir build
set PROTO=..\components\owl_proto
set CORE=%PROTO%\owl_wire.c %PROTO%\owl_crc.c %PROTO%\owl_proto.c %PROTO%\owl_wiring.c %PROTO%\owl_values.c %PROTO%\owl_frame.c %PROTO%\owl_link.c %PROTO%\owl_node.c %PROTO%\owl_catalog.c %PROTO%\owl_catalog_find.c
set GFX=..\components\owl_gfx
set SCREEN=..\components\owl_screen
set BUILT=..\components\owl_built
set INCS=/I%PROTO%\include /I%GFX%\include /I%SCREEN%\include /I%BUILT%\include
rem the drawing - owl_gfx, its letters, owl_screen and owl_built - once, as a library: each program takes
rem from it only what it calls
set DRAW=%GFX%\gfx.c %GFX%\font.c %GFX%\fonts\*.c %SCREEN%\screen.c %SCREEN%\tiles.c %SCREEN%\look.c %SCREEN%\type.c %SCREEN%\hud.c %SCREEN%\plot.c %SCREEN%\words.c %BUILT%\owl_built.c
if not exist build\draw mkdir build\draw
rem a file the drawing no longer has must not stay in its library
del /q build\draw\*.obj 2>nul
cl /nologo /W4 /WX /wd4996 /O2 /std:c11 %INCS% /I%SCREEN% /c /Fobuild\draw\ /Fdbuild\draw\ %DRAW% >build\draw.log
if errorlevel 1 (
  type build\draw.log
  echo the drawing did not build
  exit /b 1
)
lib /nologo /OUT:build\owldraw.lib build\draw\*.obj >build\lib.log
if errorlevel 1 (
  type build\lib.log
  echo the drawing's library did not build
  exit /b 1
)
set FLAGS=/nologo /W4 /WX /wd4996 /O2 /std:c11 %INCS% /Fobuild\ /Fdbuild\
cl %FLAGS% /I..\twin test.c ..\twin\twin.c port_win.c %CORE% build\owldraw.lib /Fe:build\owltest.exe >build\test.log
if errorlevel 1 (
  type build\test.log
  echo owltest did not build
  exit /b 1
)
cl %FLAGS% main.c port_win.c %CORE% build\owldraw.lib /Fe:build\owlpc.exe >build\owlpc.log
if errorlevel 1 (
  type build\owlpc.log
  echo owlpc did not build
  exit /b 1
)
if not exist build\shots mkdir build\shots
cl %FLAGS% /I%SCREEN% preview.c png.c port_win.c %CORE% build\owldraw.lib /Fe:build\owlpreview.exe >build\preview.log
if errorlevel 1 (
  type build\preview.log
  echo owlpreview did not build
  exit /b 1
)
build\owltest.exe
if errorlevel 1 exit /b 1
build\owlpreview.exe
if errorlevel 1 exit /b 1
if /i "%~1"=="run" build\owlpc.exe --line-file "%~2"
