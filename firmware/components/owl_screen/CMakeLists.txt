# owl_screen: a dashboard the controller draws itself, tile for tile as the server draws it (README.md).
# Plain C over owl_gfx, no hardware: the PC preview (firmware/pc) builds the same files.
idf_component_register(
    SRCS "screen.c" "tiles.c" "look.c" "type.c" "hud.c" "plot.c" "words.c"
    INCLUDE_DIRS "include"
    REQUIRES owl_gfx)
