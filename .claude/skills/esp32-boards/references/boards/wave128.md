# Waveshare ESP32-S3-Touch-LCD-1.28 (build `wave128`)

Waveshare's round 1.28" on an ESP32-S3, the one with touch (the -B is the same board in a metal case). Looked up for the
maintainer's own bench (2026-12-17); built the same day. The plain ESP32-S3-LCD-1.28 has no touch and
its screen's reset and light on other pins: not this build, see the end.

- Build: `wave128`, `RADAR_DISPLAY` 26 (`DISPLAY_WAVE128_240x240`), target esp32s3. New in the 0.18.5 beta, so the site
  flashes it the beta only (flow.js `inStable`).
- How sure: built 2026-12-17, not run on one. Pins from three sources that agree: Waveshare's pages
  (docs.waveshare.com/ESP32-S3-Touch-LCD-1.28), NuttX's board page esp32s3-ws-lcd128 (which reads the schematics) and
  Zephyr's board file boards/waveshare/esp32s3_touch_lcd_1_28 (its .dts and pinctrl .dtsi).
- It is the [2424s012c](../boards-others.md)'s chips (GC9A01, CST816) on other pins and an S3: the round layout, the
  round desk, the twin and the shots of the other round boards, no new drawing.

## Chip, flash, PSRAM, USB

ESP32-S3R2 ([esp32-s3](../chips/esp32-s3.md)): 2 MB of PSRAM on four lines in the chip, 16 MB flash outside
(W25Q128JVSIQ). `sdkconfig.defaults.s3lcd` (its 4 MB layout runs on the 16 MB as it is), then
`sdkconfig.defaults.s3quad` with `CONFIG_SPIRAM_MODE_QUAD=y`, the file the WT32S3 had as `.wt32s3`, renamed when this
second board needed it. USB-C through a CH343P to UART0 (TX 43, RX 44), with the auto-download circuit: flashing and the
site's console as on the CYDs.

## Screen

GC9A01A 240x240 round IPS on SPI2: SCLK 10, MOSI 11, CS 9, DC 8, its SDO on 12 (not used, written only). Reset 14, pulled
by `lcd_spi.c` (`LCD_HW_RESET`). Backlight 2 by LEDC PWM, high = lit (Zephyr drives it so). The generic GC9A01 start-up
with INVON (Zephyr's `display-inversion` agrees), `LCD_MADCTL 0x68` (MV|MX|BGR) as on both other round boards; which way is
up against this board's USB is not known yet. 40 MHz: SCLK on 10 is not the S3's IOMUX SPI pin (that is 12), so it goes
through the GPIO matrix. Strips of 16 rows, as on the round C3 boards. Panel: ../../../esp32-lcd-touch/references/panels/gc9a01.md.

## Touch

CST816S at 0x15 on SDA 6, SCL 7, INT 5 (left alone, touch.c asks the chip), reset 13. Its reset is a GPIO nothing else
lets out, so the board sets `CST816_RESET 1`: touch.c pulls 13 low 10 ms, up, and waits 100 ms before the probe (Waveshare's
and Zephyr's drivers wait 50). The two round C3 boards keep `CST816_RESET 0`: an expander or the board does it there.
../../../esp32-lcd-touch/references/touch/cst816.md.

## Left alone

The QMI8658 IMU on the same I2C (its interrupts 4 and 3), the battery's voltage on GPIO 1 (200K over 100K: volts =
3.3 / 4096 x 3 x reading), and two MOSFET lines to the battery holder that Waveshare's table puts on 4 and 5 too.

## Pins

LCD SCLK 10, MOSI 11, MISO 12, CS 9, DC 8, RST 14, BL 2. Touch SDA 6, SCL 7, INT 5, RST 13. IMU INT 4, 3. Battery 1.
BOOT 0. UART0 43, 44.

## board.h

```c
#elif RADAR_DISPLAY == DISPLAY_WAVE128_240x240
#define DISP_LCD_SPI   1
#define LCD_CHIP_GC9A01 1
#define PIN_LCD_SCLK  10
#define PIN_LCD_MOSI  11
#define PIN_LCD_MISO  (-1)      // its SDO is on 12: written only
#define PIN_LCD_DC     8
#define PIN_LCD_CS     9
#define PIN_LCD_RST   14
#define LCD_HW_RESET   1        // lcd_spi.c pulls it low a moment at the start
#define PIN_LCD_BL     2        // high = lit, PWM (Zephyr drives it so)
#define LCD_SPI_HZ    (40 * 1000 * 1000)   // SCLK 10 is not the S3's own SPI pin: through the GPIO matrix
#define LCD_MADCTL    0x68      // MV|MX|BGR, the other two round boards'
#define DISP_STRIP    16
#define PIN_I2C_SDA    6        // its QMI8658 is on this bus too, left alone
#define PIN_I2C_SCL    7
#define TOUCH_CST816   1
#define CST816_ADDR    0x15     // its INT is 5: touch.c asks the chip instead
#define PIN_T_RST     13
#define CST816_RESET   1        // touch.c pulls it
#define PIN_BUTTON     0        // BOOT
```

In core/config.h it joins the 240x240 round group (`RADAR_ROUND`) and `RADAR_TOUCH_CAL`; `RADAR_HAS_DIM` holds (a PWM
light), as on the 2424S012C.

## The plain ESP32-S3-LCD-1.28

No touch. Screen DC 8, CS 9, SCLK 10, MOSI 11, reset 12, backlight 40; the IMU on SDA 6, SCL 7 with INT 47 and 48; two
2x10 1.27 mm headers with 32 GPIOs. Not built: it would be the first round build with BOOT alone (no desk; BOOT steps
through the planes, held turns the range, the site sets the rest, as on the RPi LCD and the HW-656). The `wave128` build on
it most likely shows nothing and drives only free header pins there (2, 13, 14).

## To learn

A picture and light; the colours (a negative is the inversion); which way is up against the USB (SET's upside down turns it
over, a quarter turn would be another MADCTL); "CST816 at 0x15" in the start log, and the 5 crosses; no stripes at 40 MHz.
