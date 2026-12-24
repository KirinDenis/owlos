@echo off
rem owlscreen.dll: the controllers' screen drawing (firmware/components/owl_gfx, owl_screen) as a library for
rem the server's painter (Owlos.Render), with Visual Studio 2022's compiler. Owlos.Render's build runs this
rem when a C file changed; build.sh is the same on Linux and macOS.
rem Exit code: 0 built, 1 it did not build, 9 no compiler here.
setlocal
set VCVARS=C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat
if not exist "%VCVARS%" (
  echo Visual Studio 2022 C++ tools not found: %VCVARS%
  echo the server's screens are drawn by owlscreen.dll, built from the firmware's C with them
  exit /b 9
)
call "%VCVARS%" >nul
cd /d "%~dp0"
if not exist build mkdir build
del /q build\*.obj 2>nul
set GFX=..\..\firmware\components\owl_gfx
set SCREEN=..\..\firmware\components\owl_screen
set SRC=owlscreen.c %GFX%\gfx.c %GFX%\font.c %GFX%\fonts\*.c %SCREEN%\screen.c %SCREEN%\tiles.c %SCREEN%\look.c %SCREEN%\type.c %SCREEN%\hud.c %SCREEN%\plot.c %SCREEN%\words.c
cl /nologo /W4 /WX /wd4996 /O2 /std:c11 /LD /I%GFX%\include /I%SCREEN%\include /I%SCREEN% /Fobuild\ /Fdbuild\ %SRC% /Fe:build\owlscreen.dll >build\cl.log
if errorlevel 1 (
  type build\cl.log
  echo owlscreen.dll did not build
  exit /b 1
)
echo built build\owlscreen.dll
