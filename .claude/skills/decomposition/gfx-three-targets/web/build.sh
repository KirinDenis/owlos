#!/bin/sh
# the scenes in a web page (Linux, macOS): core/ and each scene built for WebAssembly
#   ./build.sh            both scenes at 320x240: basics.js/.wasm and aquarium.js/.wasm here
#   ./build.sh 480 320    another screen size
# needs emcc on the PATH (source emsdk_env.sh first). then serve this folder over http, for
# example with npx serve, and open index.html
set -e
cd "$(dirname "$0")"
W=${1:-320}
H=${2:-240}
one() {
    emcc -O2 -I../core -DGFX_W="$W" -DGFX_H="$H" main.c ../core/gfx.c ../core/micro.c ../"$1"/*.c \
        -sMODULARIZE=1 -sEXPORT_NAME="$2" -sENVIRONMENT=web \
        -sEXPORTED_FUNCTIONS=_web_init,_web_frame,_web_touch,_web_width,_web_height \
        -sEXPORTED_RUNTIME_METHODS=HEAPU8 -o "$1.js"
}
one basics Basics
one aquarium Aquarium
echo "built basics.js and aquarium.js, ${W}x$H"
