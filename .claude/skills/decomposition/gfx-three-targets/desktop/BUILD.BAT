@echo off
rem the scene on the PC: built with MSVC, run through its session, the shots written as PNG files
rem   BUILD.BAT                    the aquarium at 320x240, shots in shots\aquarium
rem   BUILD.BAT basics             the first scene
rem   BUILD.BAT aquarium 480 320   another screen size: shots in shots\aquarium-480x320
rem   BUILD.BAT aquarium round     the round 240x240 glass: shots in shots\aquarium-round
rem   BUILD.BAT aquarium 320 240 film   a film of frames too (see main.c), or: aquarium round film
rem the scene's and core's files are the very ones the ESP32 and the web page build
setlocal
cd /d "%~dp0"
set SCENE=%~1
if "%SCENE%"=="" set SCENE=aquarium
set W=%~2
set H=%~3
set FILM=%~4
set ROUND=0
if /i "%W%"=="round" (
  set ROUND=1
  set FILM=%~3
)
if "%ROUND%"=="1" (
  set W=240
  set H=240
)
if "%W%"=="" set W=320
if "%H%"=="" set H=240
if not exist "..\%SCENE%\" (
  echo no scene %SCENE%: pick basics or aquarium
  exit /b 1
)
set VCVARS=C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat
if not exist "%VCVARS%" set VCVARS=C:\Program Files\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat
if not exist "%VCVARS%" (
  echo Visual Studio 2022 C++ tools not found, or build with build.sh and gcc or clang
  exit /b 1
)
call "%VCVARS%" >nul
rem vcvars may leave another folder current
cd /d "%~dp0"
set NAME=%SCENE%
if not "%W%x%H%"=="320x240" set NAME=%SCENE%-%W%x%H%
if "%ROUND%"=="1" set NAME=%SCENE%-round
if not exist build\%NAME% mkdir build\%NAME%
cl /nologo /O2 /W3 /std:c11 /D_CRT_SECURE_NO_WARNINGS /DGFX_W=%W% /DGFX_H=%H% /DGFX_ROUND=%ROUND% /I..\core ^
   /Fobuild\%NAME%\ /Febuild\%NAME%\desktop.exe ^
   main.c png.c ..\core\gfx.c ..\core\micro.c ..\%SCENE%\*.c
if errorlevel 1 exit /b 1
if not exist shots mkdir shots
build\%NAME%\desktop.exe shots\%NAME% %FILM%
