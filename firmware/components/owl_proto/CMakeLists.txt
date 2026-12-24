# owl_proto: the protocol's C (docs/PROTOCOL.md), plain C99. The PC board (firmware/pc) builds the same
# files with Windows' crypto (pc/port_win.c); on a board, port_esp.c gives owl_port.h from mbedTLS.
idf_component_register(
    SRCS "owl_wire.c" "owl_crc.c" "owl_proto.c" "owl_wiring.c" "owl_values.c" "owl_frame.c"
         "owl_link.c" "owl_node.c" "owl_catalog.c" "owl_catalog_find.c" "port_esp.c"
    INCLUDE_DIRS "include"
    PRIV_REQUIRES mbedtls esp_hw_support)
