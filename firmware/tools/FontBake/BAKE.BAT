@echo off
rem Bakes the fonts a controller draws its screens with (components\owl_gfx\README.md) from the server's
rem DejaVu Sans Condensed, a C file a size in components\owl_gfx\fonts, and a sheet of each font's
rem letters at four times their size in bin\sheets, to look at.
rem   BAKE.BAT        every font again (the old files in components\owl_gfx\fonts go first)
rem A font is named by its face and its em in pixels, the size the server sets text at: FONT_BOOK_10 is
rem the server's Book at 10. The words come in every size a tile's small words are (8 to 18), so a label
rem takes the room it takes on the server; the bigger sizes are a step of about a tenth apart. The small
rem sizes hold whole alphabets, the big ones what is written that big.
rem Needs the .NET 8 SDK on Windows: FontBake draws the letters with Windows' own GDI+.
rem Exit code: 0 every font baked, 1 a build or a font failed.
setlocal
cd /d "%~dp0"
dotnet build -c Release -nologo -v q
if errorlevel 1 exit /b 1
set BAKE=bin\Release\net8.0-windows\FontBake.exe
set TTF=..\..\..\server\fonts
set BOOK=%TTF%\DejaVuSansCondensed.ttf
set BOLD=%TTF%\DejaVuSansCondensed-Bold.ttf
set OUT=..\..\components\owl_gfx\fonts
set SHEETS=bin\sheets
if not exist %SHEETS% mkdir %SHEETS%
if exist %OUT%\font_*.c del /q %OUT%\font_*.c
rem WORDS, what a person writes: ASCII, Latin-1, Latin Extended-A, the Romanian commas, the accents on
rem their own, Cyrillic, the dashes, the quotes, the bullet, the ellipsis, per mille, the euro, the minus
set WORDS=32-126,160-383,536-539,710,711,728-733,1024-1119,8211,8212,8216,8217,8220,8221,8226,8230,8240,8364,8722
rem LATIN, a value in words: ASCII, Latin-1, the dashes, the quotes, the bullet, the ellipsis, the euro, the minus
set LATIN=32-126,160-255,8211,8212,8216,8217,8220,8221,8226,8230,8364,8722
rem UNITS, a unit or a date beside a big value: ASCII, the degree, the squares, micro, the dot, the dashes, the minus
set UNITS=32-126,176,178,179,181,183,8211,8212,8230,8722
rem FIGURES, a number or the time on a whole tile: the space, the percent, + , - . / 0 to 9 :, the degree, the dash, the minus
set FIGURES=32,37,43-58,176,8212,8722
rem Book: the words of a tile at each of their sizes, then a unit beside a value
for %%A in (8 9 10 11 12 13 14 15 16 17 18) do call :bake "%BOOK%" BOOK_%%A em:%%A "%WORDS%"
for %%A in (21 24 27 30 35) do call :bake "%BOOK%" BOOK_%%A em:%%A "%UNITS%"
rem Bold: a value in words or a title, then the values themselves - the figures a step of about a tenth
rem apart, as a value is a tile's own and drawn as near its size as can be
for %%A in (8 10 11 13 16 19) do call :bake "%BOLD%" BOLD_%%A em:%%A "%WORDS%"
call :bake "%BOLD%" BOLD_22 em:22 "%LATIN%"
for %%A in (27 32 38) do call :bake "%BOLD%" BOLD_%%A em:%%A "%UNITS%"
for %%A in (35 42 46 51 58 64 70 80 89 102 115) do call :bake "%BOLD%" BOLD_%%A em:%%A "%FIGURES%"
if exist %SHEETS%\failed (
  del %SHEETS%\failed
  echo a font failed
  exit /b 1
)
echo every font baked
exit /b 0

rem :bake FACE NAME SIZE RANGES - one font, its C file named after it in lower case
:bake
set NAME=%~2
set FILE=%NAME:BOOK=book%
set FILE=%FILE:BOLD=bold%
%BAKE% %1 %NAME% %3 "%~4" %OUT%\font_%FILE%.c %SHEETS%\%NAME%.png
if errorlevel 1 echo.>%SHEETS%\failed
exit /b 0
