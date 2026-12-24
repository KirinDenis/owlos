# owl_gfx: the strip renderer and the letters a controller draws its own screens with (README.md). Plain C,
# no hardware: the PC preview (firmware/pc) and the panel's WebAssembly twin build the same files.
# Every baked font is its own file in fonts/: the firmware links only the ones its screens name.
idf_component_register(
    SRC_DIRS "." "fonts"
    INCLUDE_DIRS "include")
