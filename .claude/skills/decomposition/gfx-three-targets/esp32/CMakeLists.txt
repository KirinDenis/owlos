# the scene on an ESP32 board: the board's own code in main/, and beside it the very files the PC
# and the web page build, core/ and one scene folder. BUILD.BAT and build.sh pass these:
#   BOARD  cyd28   ESP32-2432S028R, the 2.8" "cheap yellow display": ESP32, 320x240, resistive touch
#          cyd35   ESP32-3248S035R, the 3.5" CYD: ESP32, 480x320 ST7796, resistive touch on its bus
#          round   Elecrow CrowPanel 1.28" round: ESP32-C3, 240x240 GC9A01, capacitive touch
#   SCENE  aquarium (the default) or basics
# and IDF_TARGET, the chip: esp32 for cyd28 and cyd35, esp32c3 for round
cmake_minimum_required(VERSION 3.16)

if(NOT DEFINED BOARD)
    set(BOARD cyd28)
endif()
if(NOT DEFINED SCENE)
    set(SCENE aquarium)
endif()
if(NOT EXISTS "${CMAKE_CURRENT_LIST_DIR}/../${SCENE}")
    message(FATAL_ERROR "no scene ${SCENE}: pick aquarium or basics")
endif()

include($ENV{IDF_PATH}/tools/cmake/project.cmake)

# the screen's size goes to every file as a definition, not through a header: core/gfx.c is built
# with it too, and a size known to some files and not to others draws into the wrong rows
if(BOARD STREQUAL "cyd28")
    set(GFX_DEFS GFX_W=320 GFX_H=240 GFX_ROUND=0 BOARD_CYD28=1)
elseif(BOARD STREQUAL "cyd35")
    set(GFX_DEFS GFX_W=480 GFX_H=320 GFX_ROUND=0 BOARD_CYD35=1)
elseif(BOARD STREQUAL "round")
    set(GFX_DEFS GFX_W=240 GFX_H=240 GFX_ROUND=1 BOARD_ROUND=1)
else()
    message(FATAL_ERROR "no board ${BOARD}: pick cyd28, cyd35 or round")
endif()
foreach(d ${GFX_DEFS})
    idf_build_set_property(COMPILE_DEFINITIONS "${d}" APPEND)
endforeach()

project(gfx-three-targets)
