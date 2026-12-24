#!/usr/bin/env bash
# Builds the OWLOS firmware with ESP-IDF 5.5 on Linux or macOS, as BUILD.BAT does on Windows
# (firmware/README.md): one firmware for every board of a chip.
#   ./build.sh                   for the ESP32
#   ./build.sh esp32s3           for another chip: esp32 esp32s2 esp32s3 esp32c3 esp32c6
#   ./build.sh all               for every chip, one after another
#   ./build.sh esp32 /dev/ttyUSB0  build, write it to the board on that port, then show its log
# Each chip has its own build folder and sdkconfig (build_esp32 ...). A build that comes right is copied
# for the panel to flash: server/web/firmware/CHIP/, with manifest.json.
#   OWL_BUILT=FOLDER             a firmware that draws its screens itself (BUILD.BAT says more): it builds
#                                in build_CHIP_built and is never copied for the panel
#   OWL_BDIR=FOLDER              builds there, an absolute folder: the OWLOS server's own builds
set -e
here=$(cd "$(dirname "$0")" && pwd)
chip=${1:-esp32}
port=$2
chips="esp32 esp32s2 esp32s3 esp32c3 esp32c6"
if [ "$chip" = all ]; then
  for c in $chips; do
    bash "$here/build.sh" "$c"
  done
  echo "every chip built"
  exit 0
fi
case " $chips " in
  *" $chip "*) ;;
  *) echo "unknown chip $chip, pick one of: $chips all"; exit 1 ;;
esac
bdir="$here/build_$chip"
if [ -n "$OWL_BUILT" ]; then bdir="$here/build_${chip}_built"; fi
if [ -n "$OWL_BDIR" ]; then bdir="$OWL_BDIR"; fi

export IDF_PATH="${IDF_PATH:-$HOME/esp/v5.5/esp-idf}"
export IDF_TOOLS_PATH="${IDF_TOOLS_PATH:-$HOME/.espressif}"
if [ ! -f "$IDF_PATH/export.sh" ]; then
  echo "ESP-IDF not found at $IDF_PATH: install ESP-IDF 5.5 there, or set IDF_PATH"
  exit 1
fi
. "$IDF_PATH/export.sh" >/dev/null
cd "$here"
# a build folder made where the project used to be (moved or copied) keeps the old path in its CMake
# cache, and CMake refuses it: such a folder is started fresh
if [ -f "$bdir/CMakeCache.txt" ] && ! grep -qxF "CMAKE_HOME_DIRECTORY:INTERNAL=$here" "$bdir/CMakeCache.txt"; then
  echo "$bdir was made in another folder, starting it fresh"
  rm -rf "$bdir"
fi
# ESP-IDF reads sdkconfig.defaults only when it makes a build folder's sdkconfig (BUILD.BAT says more): a
# folder whose defaults changed since its sdkconfig was made has it made again from them
mkdir -p "$bdir"
cat sdkconfig.defaults > "$bdir/defaults.now"
if [ -f "sdkconfig.defaults.$chip" ]; then cat "sdkconfig.defaults.$chip" >> "$bdir/defaults.now"; fi
if [ -f "$bdir/sdkconfig" ] && ! cmp -s "$bdir/defaults.now" "$bdir/defaults.used"; then
  echo "the defaults changed since $bdir/sdkconfig was made: making it again from them"
  rm -f "$bdir/sdkconfig"
fi
mv -f "$bdir/defaults.now" "$bdir/defaults.used"
args=(-B "$bdir" "-DSDKCONFIG=$bdir/sdkconfig" "-DIDF_TARGET=$chip" "-DOWL_BUILT=$OWL_BUILT")
# a build that fails must not leave the last one behind (BUILD.BAT says why)
rm -f "$bdir/owlos.bin" "$bdir/.bin_timestamp"
if ! idf.py "${args[@]}" build; then
  echo "the build for $chip did not come right"
  exit 1
fi
if [ -n "$OWL_BUILT" ]; then
  echo "built with the screens of $OWL_BUILT: $bdir/owlos.bin, not copied for the panel"
else
  dotnet run --project "$here/../server/tools/FirmwarePack" -- "$chip" "$bdir"
fi
if [ -n "$port" ]; then idf.py "${args[@]}" -p "$port" flash monitor; fi
