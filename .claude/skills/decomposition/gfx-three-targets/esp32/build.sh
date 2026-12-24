#!/bin/sh
# the scene on a board, built with ESP-IDF 5.5 (Linux, macOS)
#   ./build.sh                          the aquarium for the 2.8" CYD (ESP32-2432S028R)
#   ./build.sh cyd35                    the aquarium for the 3.5" CYD (ESP32-3248S035R)
#   ./build.sh round                    the aquarium for the round 1.28" CrowPanel (ESP32-C3)
#   ./build.sh cyd28 basics             the first scene
#   ./build.sh cyd28 aquarium /dev/ttyUSB0   built, flashed, its log shown (Ctrl+] leaves it)
# needs the IDF's environment: . $HOME/esp/v5.5/esp-idf/export.sh first
set -e
cd "$(dirname "$0")"
BOARD=${1:-cyd28}
SCENE=${2:-aquarium}
PORT=$3
case "$BOARD" in
    cyd28) TARGET=esp32 ;;
    cyd35) TARGET=esp32 ;;
    round) TARGET=esp32c3 ;;
    *) echo "no board $BOARD: pick cyd28, cyd35 or round"; exit 1 ;;
esac
if [ ! -d "../$SCENE" ]; then
    echo "no scene $SCENE: pick aquarium or basics"
    exit 1
fi
BDIR=build/$BOARD-$SCENE
ARGS="-B $BDIR -DSDKCONFIG=$PWD/$BDIR/sdkconfig -DIDF_TARGET=$TARGET -DBOARD=$BOARD -DSCENE=$SCENE"
if [ -z "$PORT" ]; then
    idf.py $ARGS build
else
    idf.py $ARGS -p "$PORT" build flash monitor
fi
