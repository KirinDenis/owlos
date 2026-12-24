cmake_minimum_required(VERSION 3.16)

# core/ = everything that doesnt touch hardware (the sky, the demo, fonts, drawing),
# the PC preview in tools/preview builds the same files
# NOTE: flash is 40 MHz in sdkconfig.defaults, at 80 MHz the CYD hangs
set(EXTRA_COMPONENT_DIRS "${CMAKE_CURRENT_LIST_DIR}/../core")

# which screen, see core/config.h. BUILD.BAT passes it, 1 (the 320x240 CYD) if nobody does
if(NOT DEFINED RADAR_DISPLAY)
    set(RADAR_DISPLAY 1)
endif()

# the moving layer (chipguyhere's, main/ovl.c) on the 5" CrowPanels too, since the 0.17 beta: the
# Advance 5.0 (10) and the plain 5.0 (18), fed by chipguyhere's 7/7B library with their own pins and
# clocks (main/board.h). experimental: no such board here. a number taken out of this line puts that
# board back on main/lcd_rgb.c, the whole picture drawn again for every frame, as up to 0.16
set(RADAR_RGB_LAYER 0)
if(RADAR_DISPLAY EQUAL 10 OR RADAR_DISPLAY EQUAL 18)
    set(RADAR_RGB_LAYER 1)
endif()

# a board whose settings differ from the rest on its chip: its own file goes after
# sdkconfig.defaults and sdkconfig.defaults.<chip> and wins over them. read only when a build
# folder's sdkconfig is made
if(RADAR_DISPLAY EQUAL 7 OR RADAR_DISPLAY EQUAL 9 OR RADAR_DISPLAY EQUAL 21 OR RADAR_DISPLAY EQUAL 23)   # the S3 boards with an LCD (21: the Freenove FNK0104N, 23: an ILI9488 by hand)
    set(SDKCONFIG_DEFAULTS "${CMAKE_CURRENT_LIST_DIR}/sdkconfig.defaults;${CMAKE_CURRENT_LIST_DIR}/sdkconfig.defaults.s3lcd")
elseif(RADAR_DISPLAY EQUAL 24 OR RADAR_DISPLAY EQUAL 26)   # S3 boards with an LCD and their PSRAM on four lines: the WT32S3-28S PRO (N8R2), the Waveshare 1.28 (S3R2)
    set(SDKCONFIG_DEFAULTS "${CMAKE_CURRENT_LIST_DIR}/sdkconfig.defaults;${CMAKE_CURRENT_LIST_DIR}/sdkconfig.defaults.s3lcd;${CMAKE_CURRENT_LIST_DIR}/sdkconfig.defaults.s3quad")
elseif(RADAR_DISPLAY EQUAL 10 OR RADAR_DISPLAY EQUAL 11 OR RADAR_DISPLAY EQUAL 13 OR RADAR_DISPLAY EQUAL 14 OR
       RADAR_DISPLAY EQUAL 15 OR RADAR_DISPLAY EQUAL 16 OR RADAR_DISPLAY EQUAL 18)   # and those with an RGB panel (15, 16: the Waveshare 7/7B, 18: the plain CrowPanel 5.0)
    set(SDKCONFIG_DEFAULTS "${CMAKE_CURRENT_LIST_DIR}/sdkconfig.defaults;${CMAKE_CURRENT_LIST_DIR}/sdkconfig.defaults.s3lcd;${CMAKE_CURRENT_LIST_DIR}/sdkconfig.defaults.s3rgb")
    if(RADAR_DISPLAY EQUAL 15 OR RADAR_DISPLAY EQUAL 16 OR RADAR_RGB_LAYER)   # the moving layer's memory
        list(APPEND SDKCONFIG_DEFAULTS "${CMAKE_CURRENT_LIST_DIR}/sdkconfig.defaults.layer")
    endif()
    if(RADAR_DISPLAY EQUAL 15 OR RADAR_DISPLAY EQUAL 16)
        list(APPEND SDKCONFIG_DEFAULTS "${CMAKE_CURRENT_LIST_DIR}/sdkconfig.defaults.wave7")
    endif()
elseif(RADAR_DISPLAY EQUAL 22)   # the ESP32-2424S012C (johntheweegie): 4 MB of flash, not the round CrowPanel's 2
    set(SDKCONFIG_DEFAULTS "${CMAKE_CURRENT_LIST_DIR}/sdkconfig.defaults;${CMAKE_CURRENT_LIST_DIR}/sdkconfig.defaults.2424s012c")
elseif(RADAR_DISPLAY EQUAL 17)   # the Guition JC8012P4A1C (chipguyhere): after sdkconfig.defaults.esp32p4, the Tab5's
    set(SDKCONFIG_DEFAULTS "${CMAKE_CURRENT_LIST_DIR}/sdkconfig.defaults;${CMAKE_CURRENT_LIST_DIR}/sdkconfig.defaults.jc8012")
endif()

include($ENV{IDF_PATH}/tools/cmake/project.cmake)

idf_build_set_property(COMPILE_DEFINITIONS "RADAR_DISPLAY=${RADAR_DISPLAY}" APPEND)
idf_build_set_property(COMPILE_DEFINITIONS "RADAR_RGB_LAYER=${RADAR_RGB_LAYER}" APPEND)

# the version is the first "## " line of CHANGES.md: the site shows that file as the history and
# publishes the same number in version.json, which the board compares its own with
set(CHANGES "${CMAKE_CURRENT_LIST_DIR}/../CHANGES.md")
file(STRINGS "${CHANGES}" FLIGHT_VERSION REGEX "^## [0-9]" LIMIT_COUNT 1)
# "(beta)" on that line: a beta build. the site keeps it beside the stable, and it follows the site's
# betas where a stable build follows only the stable (main.c update_check)
set(FLIGHT_BETA 0)
if(FLIGHT_VERSION MATCHES "\\(beta\\)")
    set(FLIGHT_BETA 1)
endif()
string(REGEX REPLACE "^## ([0-9.]+).*" "\\1" FLIGHT_VERSION "${FLIGHT_VERSION}")
if(NOT FLIGHT_VERSION MATCHES "^[0-9]+(\\.[0-9]+)*$")
    message(FATAL_ERROR "no version in ${CHANGES}: its first \"## \" line should be one, like ## 0.3")
endif()
set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS "${CHANGES}")   # a new version: configure again
idf_build_set_property(COMPILE_DEFINITIONS "FLIGHT_VERSION=\"${FLIGHT_VERSION}\"" APPEND)
idf_build_set_property(COMPILE_DEFINITIONS "FLIGHT_BETA=${FLIGHT_BETA}" APPEND)
project(owlos-flight-radar)
