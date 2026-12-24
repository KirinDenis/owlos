# the board's own code is in here. the scene and the renderer are not copied in: they are the
# files one and two folders up, the same ones the PC and the web page build
set(EX "${CMAKE_CURRENT_LIST_DIR}/../..")
if(NOT DEFINED SCENE)
    set(SCENE aquarium)
endif()
file(GLOB SCENE_SRCS "${EX}/${SCENE}/*.c")
idf_component_register(SRCS "main.c" "lcd.c" "touch.c" "i2c_bus.c" "align.c"
                            "${EX}/core/gfx.c" "${EX}/core/micro.c" ${SCENE_SRCS}
                       INCLUDE_DIRS "." "${EX}/core"
                       REQUIRES esp_lcd esp_driver_spi esp_driver_gpio esp_driver_ledc esp_driver_i2c
                                nvs_flash esp_timer)
