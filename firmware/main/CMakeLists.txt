# The board's own parts: the link and the node are the owl_proto component, the same C the PC board runs.
# The screens it draws itself (built.c) are built in from built/built_screens.h - none - or from the
# built_screens.h in the folder OWL_BUILT names (BUILD.BAT: the server's build.h for one controller).
if(OWL_BUILT)
    file(TO_CMAKE_PATH "${OWL_BUILT}" built)
    get_filename_component(built "${built}" ABSOLUTE BASE_DIR "${CMAKE_SOURCE_DIR}")
    if(NOT EXISTS "${built}/built_screens.h")
        message(FATAL_ERROR "OWL_BUILT names ${built}, which holds no built_screens.h")
    endif()
else()
    set(built "${CMAKE_CURRENT_LIST_DIR}/built")
endif()
idf_component_register(
    SRCS "main.c" "store.c" "net.c" "console.c" "devices.c" "sensors.c" "i2c_bus.c" "screens.c" "built.c"
    INCLUDE_DIRS "."
    PRIV_INCLUDE_DIRS "${built}"
    REQUIRES owl_proto
    PRIV_REQUIRES owl_built nvs_flash esp_wifi esp_netif esp_event lwip esp_timer esp_driver_gpio esp_driver_ledc app_update
                  esp_driver_rmt esp_driver_spi esp_driver_uart esp_driver_tsens esp_adc hal esp_hw_support)
