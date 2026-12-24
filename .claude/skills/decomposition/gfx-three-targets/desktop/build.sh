#!/bin/sh
# the scene on the PC (Linux, macOS): built with cc, run through its session, shots as PNG files
#   ./build.sh                    the aquarium at 320x240, shots in shots/aquarium
#   ./build.sh basics             the first scene
#   ./build.sh aquarium 480 320   another screen size: shots in shots/aquarium-480x320
#   ./build.sh aquarium round     the round 240x240 glass: shots in shots/aquarium-round
#   ./build.sh aquarium 320 240 film   a film of frames too (see main.c), or: aquarium round film
set -e
cd "$(dirname "$0")"
SCENE=${1:-aquarium}
W=${2:-320}
H=${3:-240}
FILM=$4
ROUND=0
if [ "$W" = "round" ]; then
    ROUND=1
    FILM=$3
    W=240
    H=240
fi
if [ ! -d "../$SCENE" ]; then
    echo "no scene $SCENE: pick basics or aquarium"
    exit 1
fi
NAME=$SCENE
if [ "${W}x$H" != "320x240" ]; then
    NAME=$SCENE-${W}x$H
fi
if [ "$ROUND" = "1" ]; then
    NAME=$SCENE-round
fi
mkdir -p "build/$NAME" shots
${CC:-cc} -O2 -std=c11 -Wall -DGFX_W="$W" -DGFX_H="$H" -DGFX_ROUND="$ROUND" -I../core \
    -o "build/$NAME/desktop" main.c png.c ../core/gfx.c ../core/micro.c ../"$SCENE"/*.c -lm
"build/$NAME/desktop" "shots/$NAME" $FILM
