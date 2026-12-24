# The OWLOS firmware: one firmware for every board (docs/ARCHITECTURE.md). What a board runs - its
# sensors, actuators, displays and their pins - comes from the server as a wiring set in the panel.
# Built by BUILD.BAT, a build folder and an sdkconfig per chip.
cmake_minimum_required(VERSION 3.16)

# The version lives in one place, owl_version.h: HELLO, the console's READY and the app's own header say it.
file(STRINGS "${CMAKE_CURRENT_LIST_DIR}/components/owl_proto/include/owl_version.h" owl_version_line REGEX "^#define OWLOS_VERSION ")
string(REGEX REPLACE "^#define OWLOS_VERSION \"([^\"]+)\".*" "\\1" PROJECT_VER "${owl_version_line}")
# A firmware the OWLOS server builds names its build after a plus (main/build_id.h), and so does its header:
# that is where the PC board reads the version of a firmware it takes over the air (firmware/pc).
if(OWL_BUILT)
    file(TO_CMAKE_PATH "${OWL_BUILT}" owl_built_dir)
    if(EXISTS "${owl_built_dir}/built_id.h")
        file(STRINGS "${owl_built_dir}/built_id.h" owl_build_line REGEX "^#define OWL_BUILD_ID ")
        string(REGEX REPLACE "^#define OWL_BUILD_ID \"([^\"]+)\".*" "\\1" owl_build_id "${owl_build_line}")
        set(PROJECT_VER "${PROJECT_VER}+${owl_build_id}")
        set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS "${owl_built_dir}/built_id.h")
    endif()
endif()

include($ENV{IDF_PATH}/tools/cmake/project.cmake)
project(owlos)
