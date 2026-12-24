# The board's own parts: the link and the node are the owl_proto component, the same C the PC board runs.
idf_component_register(
    SRCS "main.c" "store.c" "net.c" "console.c" "devices.c" "sensors.c" "i2c_bus.c" "screens.c"
    INCLUDE_DIRS "."
    REQUIRES owl_proto
    PRIV_REQUIRES nvs_flash esp_wifi esp_netif esp_event lwip esp_timer esp_driver_gpio esp_driver_ledc
                  esp_driver_rmt esp_driver_spi esp_driver_uart esp_driver_tsens esp_adc hal esp_hw_support)
