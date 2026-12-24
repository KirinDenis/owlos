/* the two boards: their pins and parts. the build picks one (CMakeLists.txt, BOARD), the screen's
 * size comes with it as GFX_W and GFX_H. pins and screen start-ups are OWLOS Flight Radar's for the
 * same boards (firmware/main/board.h there), where both run */
#pragma once

#if BOARD_CYD28
/* ESP32-2432S028R, the 2.8" "cheap yellow display". a classic ESP32: two cores with a floating
 * point unit, no PSRAM. the screen on SPI, the resistive touch on pins of its own */
#define BOARD_NAME     "2.8in CYD"
#define LCD_KIND_CYD   1
#define PIN_LCD_SCLK   14
#define PIN_LCD_MOSI   13
#define PIN_LCD_MISO   (-1)       /* write only: leave strapping pin 12 alone */
#define PIN_LCD_DC     2
#define PIN_LCD_CS     15
#define PIN_LCD_BL     21         /* the backlight, PWM */
#define LCD_SPI_HZ     (40 * 1000 * 1000)
#define LCD_MADCTL     0xE8       /* landscape: MY|MX|MV|BGR */
#define STRIP_ROWS     24         /* 240 / 24 = 10 strips a frame */
/* the XPT2046 bit-banged on its own pins: cheap, and the screen's bus stays the screen's.
 * 36 and 39 are input only */
#define TOUCH_XPT2046  1
#define PIN_T_CLK      25
#define PIN_T_MOSI     32
#define PIN_T_MISO     39
#define PIN_T_CS       33
#define PIN_T_IRQ      36
#define PIN_BUTTON     0          /* BOOT */

#elif BOARD_CYD35
/* ESP32-3248S035R, the 3.5" CYD (LCDWIKI's E32R35T has the same screen and touch pins). a classic
 * ESP32, no PSRAM: the ST7796 480x320 on SPI, the resistive XPT2046 on the same bus with its own
 * chip select. the C version's capacitive GT911 is not in this example (Flight Radar has it) */
#define BOARD_NAME     "3.5in CYD"
#define LCD_KIND_ST7796 1
#define PIN_LCD_SCLK   14
#define PIN_LCD_MOSI   13
#define PIN_LCD_MISO   12         /* only the touch reads it */
#define PIN_LCD_DC     2
#define PIN_LCD_CS     15
#define PIN_LCD_BL     27         /* the backlight, PWM */
#define LCD_SPI_HZ     (40 * 1000 * 1000)
#define LCD_MADCTL     0xE8       /* landscape: MY|MX|MV|BGR */
#define STRIP_ROWS     20         /* 320 / 20 = 16 strips: 480 wide, so lower strips than the 2.8"'s */
#define TOUCH_XPT2046_SPI 1
#define PIN_T_CS       33
#define PIN_T_IRQ      36
#define PIN_BUTTON     0          /* BOOT */

#elif BOARD_ROUND
/* Elecrow CrowPanel 1.28" round: an ESP32-C3, one RISC-V core and no floating point unit. the
 * GC9A01 240x240 on SPI; its reset, the touch's reset and the backlight on a PI4IOE5V6408 I2C
 * expander, the CST816 touch on the same I2C */
#define BOARD_NAME     "1.28in round"
#define LCD_KIND_GC9A01 1
#define PIN_LCD_SCLK   6
#define PIN_LCD_MOSI   7
#define PIN_LCD_MISO   (-1)
#define PIN_LCD_DC     2
#define PIN_LCD_CS     10
#define PIN_LCD_BL     (-1)       /* on the expander */
#define LCD_SPI_HZ     (80 * 1000 * 1000)   /* the C3's IOMUX pins. snow on the screen: try 40 */
#define LCD_MADCTL     0x68       /* MV|MX|BGR */
#define STRIP_ROWS     24
#define PIN_I2C_SDA    4
#define PIN_I2C_SCL    5
#define IOEX_ADDR      0x43
#define IOEX_BIT_BL    (1 << 2)
#define IOEX_BIT_TRST  (1 << 3)   /* the touch's reset */
#define IOEX_BIT_RST   (1 << 4)   /* the screen's reset */
#define TOUCH_CST816   1
#define CST816_ADDR    0x15
#define PIN_BUTTON     9          /* BOOT on the C3 */

#else
#error "no board: the build sets BOARD_CYD28 or BOARD_ROUND (CMakeLists.txt)"
#endif
