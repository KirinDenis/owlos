# ILI9488 and XPT2046 wired to an ESP32-S3 by hand (build `ili9488s3`)

A group member's own wiring, asked 2026-11-04 whether the radar can run bigger ("ILI9488 TFT's or a Guition ESP32-S3
JC8048W550", "it works great, just needs a bigger display size option"). Built 2026-12-12 in the 0.18 beta.

- Build: `ili9488s3`, `RADAR_DISPLAY` 23 (`DISPLAY_ILI9488S3_480x320`), target esp32s3, the beta only on the site.
  How sure: built, not run on one; the pins from a small drawing, so not sure of every digit. The asker will rewire
  if asked.
- Which S3 board (flash, PSRAM), 3.5" or 4.0", and whether they would test: not known.
- FusionEdge's reference board is also an S3 with an ILI9488 module, on other pins: [s3-ili9488](s3-ili9488.md).

## What it is

480x320, the 3.5" layout's size, so the screens are drawn already. ILI9488 over SPI, XPT2046 touch on pins of its own.
Panel: ../../../esp32-lcd-touch/references/panels/ili9488.md. Chip: [esp32-s3](../chips/esp32-s3.md).

## Pins, as read from the drawing

3.3V, GND, CS 10, RST 15, D/C 9, SDI 11, SCK 12, BL 8. Touch: TCK 14, TCS 18, TDI 17, TDO 47. SDO and PEN not
connected. The SD card's wires go off the picture.

## In the firmware (built)

1. 18-bit pixels over SPI: `LCD_CHIP_ILI9488` makes `LCD_BPP` 3 in lcd_spi.c and the strips go out through `pack666`,
   the top 6 bits of each colour, no dither, no swap. At 27 MHz asked (26.7 on the S3, what TFT_eSPI's ILI9488 setups
   run, and wires by hand) a frame of 460,800 bytes is 138 ms: about 7 a second at most.
2. `LCD_HW_RESET`: lcd_spi.c pulls `PIN_LCD_RST` low 10 ms, then waits 120 ms, before the start-up.
3. The XPT2046 bit-banged with no `PIN_T_IRQ`: `irq_init` only says so, `PEN_UP()` is 0, `s_irq` stays 0 and every
   sample asks the chip.

`LCD_MADCTL 0x28` (MV|BGR, TFT_eSPI's rotation 1), BGR first, RGB behind BOOT; strips of 16 rows, no second core; the
other LCD S3s' settings (`sdkconfig.defaults.s3lcd`: the 4 MB layout, octal PSRAM if there is any). App 1,473,440 bytes
(0x167BA0), 30% of the 2 MB slot free. In core/config.h it joins the 480x320 boards and `RADAR_TOUCH_CAL`; in
core/ui_int.h `WX_HUD`.

Elecrow's CrowPanel 3.5 has the same ILI9488 problem (../boards-others.md).

## To learn

The digits confirmed (send them back in text and ask for a yes), which S3 board, the screen's size, whether they would
test.
