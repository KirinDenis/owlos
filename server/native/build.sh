#!/bin/sh
# libowlscreen: the controllers' screen drawing (firmware/components/owl_gfx, owl_screen) as a library for the
# server's painter (Owlos.Render), with the system's C compiler: libowlscreen.so on Linux, .dylib on macOS.
# Owlos.Render's build runs this when a C file changed; BUILD.BAT is the same on Windows.
set -e
cd "$(dirname "$0")"
mkdir -p build
GFX=../../firmware/components/owl_gfx
SCREEN=../../firmware/components/owl_screen
LIB=build/libowlscreen.so
if [ "$(uname)" = "Darwin" ]; then
    LIB=build/libowlscreen.dylib
fi
${CC:-cc} -std=c11 -O2 -fPIC -shared -fvisibility=hidden -Wall -Wextra -Werror \
    -I"$GFX/include" -I"$SCREEN/include" -I"$SCREEN" \
    owlscreen.c "$GFX"/gfx.c "$GFX"/font.c "$GFX"/fonts/*.c \
    "$SCREEN"/screen.c "$SCREEN"/tiles.c "$SCREEN"/look.c "$SCREEN"/type.c "$SCREEN"/hud.c "$SCREEN"/plot.c "$SCREEN"/words.c \
    -lm -o "$LIB"
echo "built $LIB"
