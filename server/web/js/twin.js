// A screen's twin (docs/ARCHITECTURE.md 11.3): a screen its controller draws
// itself, drawn in this page by the controller's own C - owl_built, owl_screen
// and owl_gfx, built for WebAssembly (firmware/twin, into /twin). It draws from
// what the controller has: the bytes of its wiring and of its screen, and what
// the server sends it for the screen - the other controllers' values and the
// histories - with its own values as the server heard them. State travels,
// never pixels: the values come with the live events, the rest is read again
// when the screen changes (GET /api/things/{id}/screens/{device}/twin).

let maker = null;

/** A twin of one screen, or null when this browser cannot run one (no WebAssembly, or no module built). */
export async function twin() {
  try {
    if (!maker) {
      maker = import("/twin/owltwin.js").then((m) => m.default);
    }

    const make = await maker;
    return new Twin(await make());
  } catch {
    maker = null;
    return null;
  }
}

class Twin {
  constructor(m) {
    this.m = m;
    this.offset = 0;          // the server's clock less this browser's, in ms
    this.online = false;
    this.had = { wiring: "", screen: "", values: "", histories: "" };
  }

  /** The state the server gives for the screen: what differs from the last is taken. */
  take(state) {
    this.offset = Date.parse(state.now) - Date.now();
    this.online = state.online;
    const wiring = state.wiring !== this.had.wiring;
    if (wiring) {
      this.had.wiring = state.wiring;
      this.bytes(state.wiring, (p, n) => this.m._twin_wiring(p, n));
    }

    // a new wiring makes the screen find its display again; a new screen forgets what the server sent for the old one
    if (wiring || state.screen !== this.had.screen) {
      this.had.screen = state.screen;
      this.had.values = "";
      this.had.histories = "";
      this.bytes(state.screen, (p, n) => this.m._twin_screen(p, n));
    }

    if (state.values !== this.had.values) {
      this.had.values = state.values;
      this.bytes(state.values, (p, n) => this.m._twin_values(p, n, this.now()));
    }

    if (state.histories !== this.had.histories) {
      this.had.histories = state.histories;
      this.bytes(state.histories, (p, n) => this.m._twin_histories(p, n));
    }

    for (const p of state.properties) {
      if (typeof p.value === "string") {
        this.value(p.driver, p.name, p.value, Date.parse(p.reportedAt));
      }
    }
  }

  /** All of the next state taken again, as new: its picture drawn again even when nothing in it changed. */
  again() {
    this.had = { wiring: "", screen: "", values: "", histories: "" };
  }

  /** One of the controller's own values, as a live event brings it. */
  value(device, name, text, atMs) {
    const d = this.m.stringToNewUTF8(device);
    const n = this.m.stringToNewUTF8(name);
    const t = this.m.stringToNewUTF8(text);
    try {
      return this.m._twin_value(d, n, t, Number.isFinite(atMs) ? atMs : this.now()) === 1;
    } finally {
      this.m._free(d);
      this.m._free(n);
      this.m._free(t);
    }
  }

  /** The server's time now, as near as this browser knows it. */
  now() {
    return Date.now() + this.offset;
  }

  /** The picture on the canvas when it differs from the one there: true when it was drawn. */
  paint(canvas) {
    if (this.m._twin_due(this.now(), this.online ? 1 : 0) !== 1) {
      return false;
    }

    const w = this.m._twin_width();
    const h = this.m._twin_height();
    const at = this.m._twin_draw();
    if (at === 0) {
      return false;
    }

    if (canvas.width !== w || canvas.height !== h) {
      canvas.width = w;
      canvas.height = h;
    }

    // a copy: the module's memory may grow and move under a view of it
    const rgba = new Uint8ClampedArray(this.m.HEAPU8.subarray(at, at + w * h * 4));
    canvas.getContext("2d").putImageData(new ImageData(rgba, w, h), 0, 0);
    return true;
  }

  /**
   * Where the grid's cells and the tiles stand on the picture drawn last, in its own pixels, as the
   * controller draws them (twin_cells): { columns, rows, cells, tiles } - cells row by row, each
   * [x0, y0, x1, y1] (x1, y1 past its last); tiles in the screen's order, each { x, y, w, h, box }, box as a
   * cell's. null when there is no picture.
   */
  cells() {
    const most = 4096;
    const p = this.m._malloc(most * 2);
    try {
      const n = this.m._twin_cells(p, most);
      if (n <= 0) {
        return null;
      }

      // a copy: the module's memory may grow and move under a view of it
      const v = new Int16Array(this.m.HEAPU8.buffer, p, n).slice();
      const columns = v[0];
      const rows = v[1];
      const cells = [];
      let at = 3;
      for (let i = 0; i < columns * rows; i++, at += 4) {
        cells.push([v[at], v[at + 1], v[at + 2], v[at + 3]]);
      }

      const tiles = [];
      for (let i = 0; i < v[2]; i++, at += 8) {
        tiles.push({ x: v[at], y: v[at + 1], w: v[at + 2], h: v[at + 3], box: [v[at + 4], v[at + 5], v[at + 6], v[at + 7]] });
      }

      return { columns, rows, cells, tiles };
    } finally {
      this.m._free(p);
    }
  }

  /** The bytes of base64 text, handed to the module for the length of one call. */
  bytes(text, call) {
    const raw = atob(text || "");
    const p = this.m._malloc(Math.max(1, raw.length));
    for (let i = 0; i < raw.length; i++) {
      this.m.HEAPU8[p + i] = raw.charCodeAt(i);
    }

    try {
      return call(p, raw.length);
    } finally {
      this.m._free(p);
    }
  }
}
