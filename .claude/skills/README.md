# Skills

Copies of OWLOS's ESP32 skills (the ESP32-SKILLS collection), taken on
2026-12-24 for the road in docs/ARCHITECTURE.md section 11: a controller that
draws its own screen, the screen's twin in the browser, and firmware the
server builds. They are instructions an AI agent or a person reads before the
work. They are not code this project builds.

There is no shared core. Each OWLOS repository keeps copies of the skills it
needs, and what this one learns goes back to the collection, so the next
repository starts from it.

| Skill                             | What it covers                                                                  |
|-----------------------------------|---------------------------------------------------------------------------------|
| `esp32-ui-drawing`                | the strip renderer, baked fonts, themes, layouts, the PC preview               |
| `esp32-lcd-touch`                 | panels on esp_lcd, their start-up tables, touch, buttons and LEDs               |
| `esp32-boards`                    | the chips and the boards with a screen, one file a board                        |
| `esp32-runtime`                   | keeping ESP-IDF 5.5 firmware alive: tasks, stacks, memory, watchdogs            |
| `esp32-flash-and-settings`        | flashing from a web page, partitions, settings into a board                     |
| `esp32-data-sources`              | web services and sensors as sources, on a small heap, with their terms of use   |
| `esp32-project-playbook`          | how such a project is run, and how its skills are given away                    |
| `decomposition/gfx-three-targets` | the smallest whole copy of the renderer, built for a board, a PC and a web page |

What OWLOS took from them so far: `firmware/components/owl_gfx` (the renderer
and its fonts, from OWLOS Flight Radar) and `firmware/tools/FontBake`.
