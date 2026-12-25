// The catalog (GET /api/catalog, catalog/*.json): the chips a controller can
// be and their pins, the drivers and what each needs, the boards OWLOS knows
// with their wirings. Read once per page, and again after a read that failed.

import { api } from "./api.js";

let reading = null;

export function catalog() {
  if (!reading) {
    reading = api.get("/api/catalog").then(index);
    // a read that failed (the server away a moment) is not kept: the next call asks again
    reading.catch(() => {
      reading = null;
    });
  }

  return reading;
}

function index(c) {
  const chips = new Map(c.chips.map((x) => [x.id, x]));
  const drivers = new Map(c.drivers.map((d) => [d.id, d]));
  const boards = new Map(c.boards.map((b) => [b.id, b]));
  return {
    chips: c.chips,
    drivers: c.drivers,
    boards: c.boards,
    chip: (id) => chips.get(id),
    driver: (id) => drivers.get(id),
    board: (id) => boards.get(id),
    /** A chip's title ("ESP32-S3"); its id when the chip is not known. */
    chipTitle(chipId) {
      const chip = chips.get(chipId);
      return chip ? chip.title : chipId;
    },
    /** A pin's name on its chip ("GPIO 4", "A0"); the number when the chip is not known. */
    pinName(chipId, gpio) {
      const chip = chips.get(chipId);
      const pin = chip && chip.pins.find((p) => p.gpio === gpio);
      return pin ? pin.name : `GPIO ${gpio}`;
    },
    /** A driver's title without its long tail ("DHT11 or DHT22 (AM2302)"). */
    short(driverId) {
      const d = drivers.get(driverId);
      if (!d) {
        return driverId;
      }

      // Up to its first ":" or " (": "DHT11 or DHT22", "Partner board on a UART".
      const ends = [d.title.indexOf(":"), d.title.indexOf(" (")].filter((i) => i > 0);
      return ends.length > 0 ? d.title.slice(0, Math.min(...ends)) : d.title;
    },
  };
}
