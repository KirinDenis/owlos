# The OWLOS firmware: one firmware for every board (docs/ARCHITECTURE.md). What a board runs - its
# sensors, actuators, displays and their pins - comes from the server as a wiring set in the panel.
# Built by BUILD.BAT, a build folder and an sdkconfig per chip.
cmake_minimum_required(VERSION 3.16)

# The version lives in one place, owl_version.h: HELLO, the console's READY and the app's own header say it.
file(STRINGS "${CMAKE_CURRENT_LIST_DIR}/components/owl_proto/include/owl_version.h" owl_version_line REGEX "^#define OWLOS_VERSION ")
string(REGEX REPLACE "^#define OWLOS_VERSION \"([^\"]+)\".*" "\\1" PROJECT_VER "${owl_version_line}")

include($ENV{IDF_PATH}/tools/cmake/project.cmake)
project(owlos)
