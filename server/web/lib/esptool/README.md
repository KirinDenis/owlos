# esptool-js, kept here

The panel writes the OWLOS firmware to a board over its USB cable (js/usb/flasher.js) with Espressif's
esptool-js: the chip's own ROM loader, the stub flasher for each chip (inside this one file), compressed
writes and the chip's MD5 of what it wrote. The site's Content-Security-Policy loads nothing from
elsewhere, so the file is served from the site itself.

| File | Bytes | SHA-384 |
|---|---|---|
| `esptool.js` | 315,951 | `sha384-RwoSFV/LgpNySn4A08yx8uFHrNdpg3OZtErbRATx9oKuz7nl7FAw4E5Kz5bz3kHr` |

Taken unchanged from OWLOS Flight Radar's site (`site/vendor/esptool.js`), where it flashes the radar's
boards; the file itself does not say its version (it knows the ESP32-C5, C61, H2 and P4, so 0.5.6 or later).
Apache 2.0 licence: `LICENSE.txt`. Its own home: https://github.com/espressif/esptool-js

To take a newer version: build or download esptool-js's bundle, put it here as `esptool.js`, check
that it still exports `ESPLoader` and `Transport`, and write the new numbers above.
