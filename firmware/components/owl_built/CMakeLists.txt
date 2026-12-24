# owl_built: a screen built into the firmware - its layout built in, its settings from the server - and its
# picture made from the controller's own values (include/owl_built.h). Plain C, no hardware: the PC board
# (firmware/pc) builds the same files.
idf_component_register(SRCS "owl_built.c"
                       INCLUDE_DIRS "include"
                       REQUIRES owl_proto owl_screen)
