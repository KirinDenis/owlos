#!/bin/sh
# owltwin for a web page with Emscripten (emcc on the PATH), as BUILD.BAT builds it: into ../../server/web/twin
set -e
cd "$(dirname "$0")"
C=../components
mkdir -p ../../server/web/twin
emcc @emcc.args twin.c "$C"/owl_built/owl_built.c \
    "$C"/owl_screen/screen.c "$C"/owl_screen/tiles.c "$C"/owl_screen/look.c "$C"/owl_screen/type.c \
    "$C"/owl_screen/hud.c "$C"/owl_screen/plot.c "$C"/owl_screen/words.c \
    "$C"/owl_gfx/gfx.c "$C"/owl_gfx/font.c "$C"/owl_gfx/fonts/*.c \
    "$C"/owl_proto/owl_wire.c "$C"/owl_proto/owl_crc.c "$C"/owl_proto/owl_wiring.c "$C"/owl_proto/owl_values.c \
    "$C"/owl_proto/owl_node.c "$C"/owl_proto/owl_catalog.c "$C"/owl_proto/owl_catalog_find.c \
    -o ../../server/web/twin/owltwin.js
echo "built ../../server/web/twin/owltwin.js and owltwin.wasm"
