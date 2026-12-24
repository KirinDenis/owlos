// What a dashboard's tile can be (Domain.TileKind) and the words for it, for the dashboard's page and the
// screen editor alike: the kinds, the spans of a graph, which values a tile of a kind can show (the server's
// DashboardCheck says the same), a tile's name when the person gave it none, and the grid the tiles lie on.

// The grid's size at most: the server's own limits of a dashboard (Domain.Dashboard).
export const MAX_COLUMNS = 12;
export const MAX_ROWS = 24;

export const KINDS = [
  { id: "value", words: "A value", help: "A number with its unit and its age, its day under it." },
  { id: "gauge", words: "A gauge", help: "A number on a dial between two ends you choose." },
  { id: "graph", words: "A graph", help: "A number's history over a span you choose." },
  { id: "switch", words: "A switch", help: "A value you set: a relay on and off, a level." },
  { id: "text", words: "A text", help: "A heading or a note of your own." },
  { id: "clock", words: "The clock", help: "The time and the date." },
];

// The kinds that show a value of a controller (Domain.TileKind.ShowsValue).
export const SHOWS_VALUE = ["value", "gauge", "graph", "switch"];

export const GRAPH_SPANS = [
  { hours: 1, words: "1 hour" },
  { hours: 6, words: "6 hours" },
  { hours: 24, words: "1 day" },
  { hours: 24 * 7, words: "1 week" },
  { hours: 24 * 30, words: "1 month" },
];

/** A value a tile of this kind can show: a gauge a number, a graph no text, a switch a value one may set. */
export function suits(kind, p) {
  switch (kind) {
    case "gauge":
      return p.type === "int" || p.type === "float";
    case "graph":
      return p.type !== "text";
    case "switch":
      return p.access === "write";
    default:
      return true;
  }
}

/** A value a tile of this kind is offered: a device's own (not the controller's sys, not a device's state) that suits it. */
export function offered(kind, p) {
  return p.driver !== "sys" && p.name !== "state" && suits(kind, p);
}

/**
 * A tile's name when the person gave none: its device, and the value too when
 * the device has several - "Pump", "Air temperature" (after its controller's name).
 */
export function defaultName(dev, drv, t, valueWords) {
  const device = dev ? dev.title || dev.id : t.driver;
  const several = drv ? drv.values.filter((v) => v.name !== "state").length > 1 : true;
  if (!several) {
    return device;
  }

  // "Temperature" goes small after the device; "CO2" keeps its capitals.
  const value = /^[A-Z][a-z]/.test(valueWords) ? valueWords[0].toLowerCase() + valueWords.slice(1) : valueWords;
  return `${device} ${value}`;
}

/** A tile of w by hh at x, y is inside a grid of cols columns and over no other tile - those in skip aside. */
export function fits(tiles, cols, x, y, w, hh, skip) {
  if (x < 0 || y < 0 || x + w > cols || y + hh > MAX_ROWS) {
    return false;
  }

  return tiles.every((o) => skip.includes(o) || x + w <= o.x || o.x + o.w <= x || y + hh <= o.y || o.y + o.h <= y);
}

/** The first place, row by row, where a tile of w by hh fits; null when there is none. */
export function freeSpot(tiles, cols, w, hh, skip = []) {
  for (let y = 0; y + hh <= MAX_ROWS; y++) {
    for (let x = 0; x + w <= cols; x++) {
      if (fits(tiles, cols, x, y, w, hh, skip)) {
        return { x, y };
      }
    }
  }

  return null;
}
