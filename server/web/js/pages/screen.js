// The screen editor (screen.html?thing=...&device=...): one display's screen, laid out on its own glass
// (docs/ARCHITECTURE.md 11.4). The glass is the screen's twin - the controller's own C built for
// WebAssembly (js/twin.js) - drawing the screen as the server lays it out for that controller
// (POST /api/things/{id}/screens/{device}/draft): what is seen here is what the display will show, before
// anything is kept. A tile is chosen on the glass and moved or sized there, by the pointer or the keys,
// and changed beside it; a free cell adds one. Save keeps the screen's dashboard (a display that shows the
// clock gets a dashboard of its own). Under the glass: whether the controller's firmware holds this
// layout, and its firmware - built from the screen as it is saved, and written over USB.

import { h, fill, byId, icon, busyButton } from "../dom.js";
import { api, ApiError } from "../api.js";
import * as fmt from "../format.js";
import * as live from "../live.js";
import { shell, title, say } from "../shell.js";
import { catalog } from "../catalog.js";
import { twin } from "../twin.js";
import { mountBuilds } from "../builds.js";
import { KINDS, SHOWS_VALUE, GRAPH_SPANS, MAX_COLUMNS, MAX_ROWS, offered, defaultName, fits, freeSpot } from "../tilekinds.js";

// The server's limits: a dashboard's (Domain.Dashboard, DisplayName; its grid's are tilekinds.js's), and a display lays
// out 24 tiles at most (BuiltScreens.MaxTiles); a tile is up to 6 cells high, as on the dashboard's page.
const MAX_TILES = 24;
const MAX_HIGH = 6;
const NAME_LENGTH = 40;
const TITLE_LENGTH = 80;
// The display at whole pixels, as many times its size as the glass has room for (6 at most), the glass at
// most 0.618 of the window high; a display bigger than the room is shown smaller.
const MOST_SCALE = 6;
const GLASS_HEIGHT = 0.618;
// A drag starts once the pointer has gone this far, in CSS pixels: less is a click.
const DRAG = 4;
// The firmware draws nothing in a tile under 12 pixels wide or high (tiles_draw in owl_screen's tiles.c).
const LEAST_DRAWN = 12;
const HELD_BACK = "Save the screen first: a build takes the screen as it is saved.";

const query = new URLSearchParams(location.search);
const thingId = query.get("thing") || "";
const device = query.get("device") || "";
const path = `/api/things/${encodeURIComponent(thingId)}/screens/${encodeURIComponent(device)}`;
const main = byId("main");
const view = {};
const timers = new Map();
const tileMarks = new Map();    // a tile of the draft: its mark on the glass
const freeMarks = new Map();    // "x,y": the mark of that free cell
const painted = { notes: "", built: "" };
let cat = null;
let display = null;             // the display (ScreenView)
let screens = [];               // all the person's displays: the others that show the screen's dashboard
let cards = new Map();          // every controller of the person's with its values (GET /api/things/cards), by id
const wirings = new Map();      // the wirings of the controllers on the screen: their devices' names
let saved = null;               // the screen's dashboard as saved (DashboardView); null while the display shows the clock
let base = "";                  // the screen as saved, as it is sent: a draft that differs from it has changes
let draft = null;               // the screen as it is laid out here: { name, columns, tiles }
let chosen = null;              // the chosen tile, one of draft.tiles
let side = null;                // the chosen tile's form: { el, sync() }
let face = null;                // the screen's twin
let plan = null;                // where the cells stand on the picture drawn last (Twin.cells)
let answer = null;              // the server's answer to the last draft: its layout, and the one the firmware holds
let savedLayout = "";           // the layout of the screen as saved
let problem = null;             // what the server found wrong: { words, tile } (tile: the one it names, or null)
let elsewhere = false;          // its dashboard saved from another page meanwhile
let moved = false;              // the display set to show another screen meanwhile
let scale = 0;
let sending = false;
let sendAgain = false;
let saving = false;
let gone = false;
let buildsCard = null;
let heldBack = null;            // why the firmware's Build waits, as its card was told last

await shell("displays", "Screen");
await start();

async function start() {
  try {
    const [c, list, cardList] = await Promise.all([catalog(), api.get("/api/screens"), api.get("/api/things/cards")]);
    cat = c;
    screens = list;
    cards = new Map(cardList.map((x) => [x.thing.id, x]));
    display = screens.find((v) => v.thingId === thingId && v.device === device) || null;
    if (!display) {
      away("There is no such display: its controller's wiring may have changed since the link was made.");
      return;
    }

    saved = display.dashboardId ? await api.get(`/api/dashboards/${display.dashboardId}`) : null;
  } catch (e) {
    if (!(e instanceof ApiError) || e.status !== 401) {
      away(e.message);
    }

    return;
  }

  draft = saved ? copyOf(saved) : firstScreen();
  base = formOf(draft);
  await readWirings();
  build();
  face = await twin();
  if (!face) {
    noTwin();
  } else {
    send();
  }

  listen();
  setInterval(tick, 1000);
  window.addEventListener("beforeunload", (e) => {
    if (dirty()) {
      e.preventDefault();
      e.returnValue = "";
    }
  });
}

function away(text) {
  gone = true;
  fill(main,
    h("div", { class: "alert alert-warning" }, text),
    h("a", { class: "btn btn-outline-primary", href: "/displays.html" }, "All displays"));
}

// -- the screen as it is sent ---------------------------------------------------------------

function blank(kind, x, y) {
  return { kind, x, y, w: 1, h: 1, title: "", thing: null, driver: "", name: "", min: null, max: null, hours: 0 };
}

/** A display that shows the clock: a screen of the clock alone, as it is drawn now, to lay out from. */
function firstScreen() {
  return { name: `${display.thingName} screen`.slice(0, NAME_LENGTH), columns: 1, tiles: [blank("clock", 0, 0)] };
}

function copyOf(d) {
  return {
    name: d.name,
    columns: d.columns,
    tiles: d.tiles.map((t) => ({ kind: t.kind, x: t.x, y: t.y, w: t.w, h: t.h, title: t.title || "", thing: t.thing || null, driver: t.driver || "",
      name: t.name || "", min: t.min ?? null, max: t.max ?? null, hours: t.hours || 0 })),
  };
}

function inReading(tiles) {
  return tiles.slice().sort((a, b) => a.y - b.y || a.x - b.x);
}

/** A tile as it is sent: what its kind does not use left out, as the server keeps it. */
function clean(t) {
  const shows = SHOWS_VALUE.includes(t.kind);
  return {
    kind: t.kind,
    x: t.x,
    y: t.y,
    w: t.w,
    h: t.h,
    title: t.kind === "clock" ? "" : t.title.trim(),
    thing: shows ? t.thing : null,
    driver: shows ? t.driver : "",
    name: shows ? t.name : "",
    min: t.kind === "gauge" ? t.min : null,
    max: t.kind === "gauge" ? t.max : null,
    hours: t.kind === "graph" ? t.hours : 0,
  };
}

/** The screen as it is sent: the tiles in reading order, so the server's "Tile 3" is the third a person reads. */
function request(d) {
  return { name: d.name.trim(), columns: d.columns, tiles: inReading(d.tiles).map(clean) };
}

function formOf(d) {
  return JSON.stringify(request(d));
}

function dirty() {
  return draft !== null && formOf(draft) !== base;
}

/** The same layout: the grid and each tile's kind and place, which a firmware holds; the rest are its settings. */
function sameLayout(a, b) {
  const places = (r) => JSON.stringify([r.columns, r.tiles.map((t) => [t.kind, t.x, t.y, t.w, t.h])]);
  return places(a) === places(b);
}

function rowsOf(tiles) {
  let rows = 0;
  for (const t of tiles) {
    rows = Math.max(rows, t.y + t.h);
  }

  return rows;
}

// -- the values and their names -------------------------------------------------------------

async function readWirings() {
  const want = [...new Set([thingId, ...draft.tiles.filter((t) => t.thing).map((t) => t.thing)])]
    .filter((t) => cards.has(t) && !wirings.has(t));
  const got = await Promise.all(want.map((t) => api.get(`/api/things/${t}/wiring`).catch(() => null)));
  want.forEach((t, i) => wirings.set(t, got[i]));
}

/** One controller's wiring, read once: the names of its devices. */
async function readWiring(thing) {
  if (thing && cards.has(thing) && !wirings.has(thing)) {
    wirings.set(thing, await api.get(`/api/things/${thing}/wiring`).catch(() => null));
  }
}

function propertyOf(t) {
  const c = t.thing ? cards.get(t.thing) : null;
  return c ? c.properties.find((p) => p.driver === t.driver && p.name === t.name) || null : null;
}

/** A value's device and its name for people, from its controller's wiring and the catalog. */
function valueInfo(thing, driver, name) {
  const w = wirings.get(thing);
  const dev = w ? w.devices.find((d) => d.id === driver) || null : null;
  const drv = dev ? cat.driver(dev.driver) || null : null;
  const meta = drv ? drv.values.find((v) => v.name === name) || null : null;
  return { dev, drv, meta, device: dev ? dev.title || dev.id : driver, value: meta ? meta.title : name };
}

/** The name a value's tile has when the person gave it none, as the server names it on the glass. */
function namedBy(t) {
  const c = t.thing ? cards.get(t.thing) : null;
  if (!c) {
    return `${t.driver}: ${t.name}`;
  }

  const v = valueInfo(t.thing, t.driver, t.name);
  return `${c.thing.name} · ${defaultName(v.dev, v.drv, t, v.value)}`;
}

function tileLabel(t) {
  if (t.kind === "clock") {
    return "The clock";
  }

  const own = t.title.trim();
  if (t.kind === "text") {
    return own || "A text";
  }

  return own || namedBy(t);
}

function kindWords(kind) {
  const k = KINDS.find((x) => x.id === kind);
  return k ? k.words.toLowerCase() : kind;
}

/**
 * The value a new tile of this kind shows: one not on the screen yet, the display's own controller's
 * first - only that controller's, when one is given. null when no controller has a value of the kind.
 */
function firstValue(kind, only = null) {
  const shown = new Set(draft.tiles.filter((t) => t.thing).map((t) => `${t.thing}|${t.driver}|${t.name}`));
  let order;
  if (only) {
    order = cards.has(only) ? [cards.get(only)] : [];
  } else {
    const own = cards.get(thingId);
    const rest = [...cards.values()].filter((c) => c !== own).sort((a, b) => a.thing.name.localeCompare(b.thing.name, fmt.LOCALE));
    order = own ? [own, ...rest] : rest;
  }

  let first = null;
  for (const c of order) {
    for (const p of c.properties) {
      if (!offered(kind, p)) {
        continue;
      }

      const pick = { thing: c.thing.id, p };
      if (!shown.has(`${c.thing.id}|${p.driver}|${p.name}`)) {
        return pick;
      }

      if (!first) {
        first = pick;
      }
    }
  }

  return first;
}

function newTile(x, y) {
  const pick = firstValue("value");
  const t = blank(pick ? "value" : "clock", x, y);
  if (pick) {
    t.thing = pick.thing;
    t.driver = pick.p.driver;
    t.name = pick.p.name;
  }

  return t;
}

/** A gauge's two ends: the catalog's for its value, else 0 to 100. */
function endsOf(t) {
  const m = valueInfo(t.thing, t.driver, t.name).meta;
  if (m && typeof m.min === "number" && typeof m.max === "number" && m.min < m.max) {
    return [m.min, m.max];
  }

  return [0, 100];
}

// -- the draft, drawn by the twin -----------------------------------------------------------

/** After every change of the draft: the page at once, the glass as soon as the server has laid it out. */
function changed() {
  drawAll();
  send();
}

/** One draft at a time: changes made while one is out go in the next, as they stand then. */
async function send() {
  if (!face || gone) {
    return;
  }

  if (sending) {
    sendAgain = true;
    return;
  }

  sending = true;
  const body = request(draft);
  if (body.name === "") {
    body.name = saved ? saved.name : firstScreen().name;   // a name being typed: the glass keeps the one before
  }

  try {
    const got = await api.post(`${path}/draft`, body);
    answer = got;
    if (sameLayout(body, JSON.parse(base))) {
      savedLayout = got.layout;
    }

    // a tile whose value is gone is drawn as the display draws it, and said: Save waits, as the server would refuse it
    problem = got.gone ? { words: got.gone, tile: tileNamed(got.gone, body) } : null;
    face.take(got);
    face.paint(view.canvas);
    plan = face.cells();
  } catch (e) {
    if (!(e instanceof ApiError) || e.status !== 401) {
      problem = { words: e.message, tile: tileNamed(e.message, body) };
    }
  } finally {
    sending = false;
  }

  drawAll();
  if (sendAgain) {
    sendAgain = false;
    send();
  }
}

/** The tile the server's words are about ("Tile 3: ..."), as it stands now. */
function tileNamed(words, body) {
  const m = /^Tile (\d+)/.exec(words);
  const sent = m ? body.tiles[Number(m[1]) - 1] : null;
  return sent ? draft.tiles.find((t) => t.x === sent.x && t.y === sent.y) || null : null;
}

/** Each second the twin looks again, as the controller does: the clock turns, a value grows old. */
function tick() {
  if (face && answer && !gone) {
    face.paint(view.canvas);
  }
}

// -- the page -------------------------------------------------------------------------------

function build() {
  const name = display.title || display.device;
  title(`${display.thingName} · ${name}`);

  view.nameInput = h("input", { class: "form-control", id: "screen-name", value: draft.name, maxlength: NAME_LENGTH, autocomplete: "off",
    "aria-describedby": "screen-name-error" });
  view.nameError = h("div", { class: "invalid-feedback", id: "screen-name-error" }, "Give it a name.");
  view.nameInput.addEventListener("input", () => {
    draft.name = view.nameInput.value;
    view.nameInput.classList.remove("is-invalid");
    changed();
  });
  view.columns = h("select", { class: "form-select", id: "screen-columns" },
    Array.from({ length: MAX_COLUMNS }, (_, i) => h("option", { value: i + 1 }, String(i + 1))));
  view.columns.value = String(draft.columns);
  view.columns.addEventListener("change", () => setColumns(Number(view.columns.value)));
  view.undo = h("button", { type: "button", class: "btn btn-outline-secondary" }, "Back to as saved");
  view.undo.addEventListener("click", undo);
  view.save = h("button", { type: "button", class: "btn btn-primary" }, "Save the screen");
  view.save.addEventListener("click", save);
  view.about = h("p", { class: "owl-small owl-muted mt-2 mb-0" });
  view.notes = h("div", { class: "owl-editor-notes" });

  view.canvas = h("canvas", { class: "owl-glass-picture", role: "img", width: display.width, height: display.height,
    "aria-label": `What ${name} will show` });
  view.marks = h("div", { class: "owl-editor-marks" });
  view.ghost = h("div", { class: "owl-mark-ghost", hidden: true }, h("span", { class: "owl-mark-tag" }));
  view.handle = h("span", { class: "owl-mark-size", "aria-hidden": "true", title: "Drag to size it", hidden: true });
  view.handle.addEventListener("pointerdown", (e) => {
    if (chosen) {
      e.preventDefault();
      grab(e, chosen, "size");
    }
  });
  view.face = h("div", { class: "owl-editor-face" }, view.canvas, view.marks, view.ghost, view.handle);
  view.row = h("button", { type: "button", class: "owl-editor-row" }, icon("plus"), h("span", {}, "A tile in a new row"));
  view.row.addEventListener("click", () => {
    if (view.row.getAttribute("aria-disabled") !== "true") {
      addAt(0, rowsOf(draft.tiles));
    }
  });
  view.caption = h("p", { class: "owl-editor-caption" });
  view.glass = h("div", { class: "owl-glass owl-editor-glass", role: "group", "aria-label": `The screen on ${name}, as it will show` },
    view.face, view.row, view.caption);
  view.glass.addEventListener("keydown", (e) => {
    if (e.key === "Escape" && chosen) {
      e.preventDefault();
      letGo();
    }
  });
  view.built = h("p", { class: "owl-screen-state owl-editor-built", role: "status" });
  view.sideHead = h("h2", { id: "side-head" });
  view.side = h("div", { class: "owl-body" });
  const firmwareBody = h("div", { class: "owl-body" });
  const firmware = h("section", { class: "owl-card owl-editor-firmware", "aria-labelledby": "firmware-head" },
    h("header", null, h("h2", { id: "firmware-head" }, "Firmware"), h("span", { class: "owl-small owl-muted" }, display.thingName)),
    firmwareBody);
  buildsCard = mountBuilds(firmwareBody, { thingId, cat });

  fill(main,
    h("nav", { "aria-label": "Where you are" },
      h("ol", { class: "breadcrumb owl-small mb-2" },
        h("li", { class: "breadcrumb-item" }, h("a", { href: `/displays.html#${encodeURIComponent(`${thingId}-${device}`)}` }, "Displays")),
        h("li", { class: "breadcrumb-item" }, h("a", { href: `/thing.html?id=${thingId}` }, display.thingName)),
        h("li", { class: "breadcrumb-item active", "aria-current": "page" }, name))),
    h("div", { class: "owl-board-bar" },
      h("div", { class: "owl-board-field" }, h("label", { class: "form-label", for: "screen-name" }, "Name"), view.nameInput, view.nameError),
      h("div", { class: "owl-board-field is-narrow" }, h("label", { class: "form-label", for: "screen-columns" }, "Columns"), view.columns),
      h("div", { class: "ms-auto d-flex gap-2 flex-wrap" }, view.undo, view.save)),
    view.about,
    h("div", { class: "owl-editor" },
      // what the server said of the draft goes under the glass: the picture stands still as it comes and goes
      h("div", { class: "owl-editor-screen" }, view.glass, view.notes, view.built),
      h("aside", { class: "owl-card owl-editor-side", "aria-labelledby": "side-head" }, h("header", null, view.sideHead), view.side),
      firmware));

  const card = cards.get(thingId);
  if (card) {
    buildsCard.show(card.thing);
  }

  new ResizeObserver(() => fitGlass()).observe(view.glass);
  window.addEventListener("resize", () => fitGlass());
  fitGlass();
  drawSide();
  drawAll();
}

function noTwin() {
  fill(view.glass,
    h("div", { class: "owl-editor-none" },
      h("p", { class: "mb-2" },
        "The editor draws the screen with its controller's own C, built for WebAssembly: this server has no such build, or this browser cannot run it."),
      h("p", { class: "owl-small mb-0" }, "It is built by firmware\\twin\\BUILD.BAT, with Emscripten; then open this page again."),
      saved ? h("a", { class: "btn btn-sm btn-outline-light mt-3", href: `/dashboard.html?id=${saved.id}&edit=1` }, "Lay it out on its dashboard's page")
        : null));
  view.built.hidden = true;
}

/** The display at whole pixels, as big as the glass has room for. */
function fitGlass() {
  if (!display || !view.glass || !view.glass.contains(view.face)) {
    return;
  }

  const cs = getComputedStyle(view.glass);
  const room = view.glass.clientWidth - parseFloat(cs.paddingLeft) - parseFloat(cs.paddingRight);
  const tall = Math.max(120, window.innerHeight * GLASS_HEIGHT);
  const fit = Math.min(room / display.width, tall / display.height);
  const next = fit >= 1 ? Math.min(MOST_SCALE, Math.floor(fit)) : Math.max(0.25, fit);
  if (next === scale) {
    return;
  }

  scale = next;
  const w = Math.round(display.width * scale);
  const hh = Math.round(display.height * scale);
  for (const el of [view.face, view.canvas]) {
    el.style.width = `${w}px`;
    el.style.height = `${hh}px`;
  }

  view.row.style.width = `${w}px`;
  view.canvas.classList.toggle("is-pixels", scale >= 2);
  view.glass.classList.toggle("is-round", display.round);
  const kind = [display.driverTitle, `${display.width} × ${display.height}`, display.round ? "round" : null, display.mono ? "one colour" : null]
    .filter((x) => x);
  const size = Number.isInteger(scale) ? (scale === 1 ? "pixel for pixel" : `${scale} times its size`) : "smaller than it is";
  fill(view.caption, `${kind.join(" · ")} · shown ${size}`);
  drawMarks();
}

function drawAll() {
  if (!view.save) {
    return;
  }

  drawBar();
  drawNotes();
  drawMarks();
  drawBuilt();
  if (side) {
    side.sync();
  } else {
    syncCount();
  }
}

function drawBar() {
  const changes = dirty();
  view.undo.hidden = !changes;
  busyButton(view.save, saving || !changes);
  const hold = changes ? HELD_BACK : null;
  if (hold !== heldBack) {
    heldBack = hold;
    buildsCard.hold(hold);
  }

  const also = saved ? screens.filter((v) => v.dashboardId === saved.id && !(v.thingId === thingId && v.device === device)).length : 0;
  const key = JSON.stringify([saved ? saved.id : null, saved ? saved.name : "", also]);
  if (view.about.dataset.key !== key) {
    view.about.dataset.key = key;
    if (saved) {
      fill(view.about, "The screen is the dashboard ", h("a", { href: `/dashboard.html?id=${saved.id}` }, saved.name),
        also > 0 ? `, which ${fmt.count(also, "other display")} ${also === 1 ? "shows" : "show"} too: saving changes it there as well.`
          : ": its page shows it too.");
    } else {
      fill(view.about, "This display shows the clock. Lay a screen out on its glass: Save keeps it as a dashboard of its own, and the display shows it.");
    }
  }
}

/** The tiles too small on this display to show anything, as the twin laid them out: { tiles, narrow, low }. */
function tooSmall() {
  const found = { tiles: [], narrow: false, low: false };
  if (!plan || problem) {
    return found;
  }

  for (const p of plan.tiles) {
    const narrow = p.box[2] - p.box[0] < LEAST_DRAWN;
    const low = p.box[3] - p.box[1] < LEAST_DRAWN;
    const t = draft.tiles.find((d) => d.x === p.x && d.y === p.y && d.w === p.w && d.h === p.h);
    if (t && (narrow || low)) {
      found.tiles.push(t);
      found.narrow = found.narrow || narrow;
      found.low = found.low || low;
    }
  }

  return found;
}

function drawNotes() {
  const small = tooSmall();
  const key = JSON.stringify([elsewhere, moved, problem ? problem.words : "", problem && problem.tile ? problem.tile === chosen : null,
    small.tiles.map(tileLabel), small.narrow, small.low]);
  if (painted.notes === key) {
    return;
  }

  painted.notes = key;
  const items = [];
  if (elsewhere) {
    items.push(h("div", { class: "alert alert-warning mb-0" }, "Its dashboard was saved from another page meanwhile: saving now writes over that."));
  }

  if (moved) {
    items.push(h("div", { class: "alert alert-warning mb-0" },
      "The display was set to show another screen meanwhile: saving shows this one on it again."));
  }

  if (problem) {
    const t = problem.tile;
    const show = t && t !== chosen ? h("button", { type: "button", class: "btn btn-sm btn-outline-danger ms-2" }, "Choose that tile") : null;
    if (show) {
      show.addEventListener("click", () => {
        choose(t);
        focusTile(t);
      });
    }

    items.push(h("div", { class: "alert alert-danger mb-0", role: "alert", id: "screen-problem", tabindex: "-1" }, problem.words, show));
  }

  if (small.tiles.length > 0) {
    // the twin draws them as the firmware would, that is not at all: said, or the glass only looks empty
    const one = small.tiles.length === 1;
    const fewer = small.narrow && small.low ? "Fewer rows and columns" : small.narrow ? "Fewer columns" : "Fewer rows";
    items.push(h("div", { class: "alert alert-warning mb-0" },
      `${one ? tileLabel(small.tiles[0]) + " is" : fmt.count(small.tiles.length, "tile") + " are"} too small on this display `
        + `to show anything: a tile needs ${LEAST_DRAWN} pixels each way. ${fewer} give ${one ? "it" : "them"} room.`));
  }

  fill(view.notes, items);
}

/** Whether the controller's firmware holds this layout: then it draws the screen itself, else the server does. */
function drawBuilt() {
  if (!answer) {
    return;
  }

  const changes = dirty();
  const held = answer.held;
  let mark;
  let words;
  if (held === null) {
    mark = "is-never";
    words = "Its controller has not said yet what its firmware holds: it says so when it is online.";
  } else if (held === "") {
    mark = "is-never";
    words = "Its firmware holds no screen of its own: the server draws this one and sends it as pictures. Built here, the controller draws it itself.";
  } else if (held === answer.layout) {
    mark = "is-online";
    words = changes ? "As its firmware was built: saved, the changes go to the controller as settings, and it draws the screen itself."
      : "As its firmware was built: the controller draws this screen itself.";
  } else {
    mark = "is-stale";
    words = changes && held === savedLayout
      ? "Laid out anew: saved, the server draws this screen and sends it as pictures until the controller is built again."
      : "Its firmware holds another layout: the server draws this screen and sends it as pictures until the controller is built again.";
  }

  const key = `${mark} ${words}`;
  if (painted.built !== key) {
    painted.built = key;
    fill(view.built, h("span", { class: `owl-dot ${mark}`, "aria-hidden": "true" }), h("span", {}, words));
  }
}

// -- the marks on the glass -------------------------------------------------------------------

/** Cells x, y, w by h of them on the picture drawn last, in its pixels; null when the picture has no such cells (yet). */
function boxOf(x, y, w, hh) {
  if (!plan || x < 0 || y < 0 || x + w > plan.columns || y + hh > plan.rows) {
    return null;
  }

  const a = plan.cells[y * plan.columns + x];
  const b = plan.cells[(y + hh - 1) * plan.columns + (x + w - 1)];
  return [a[0], a[1], b[2], b[3]];
}

function put(el, box) {
  el.style.left = `${box[0] * scale}px`;
  el.style.top = `${box[1] * scale}px`;
  el.style.width = `${(box[2] - box[0]) * scale}px`;
  el.style.height = `${(box[3] - box[1]) * scale}px`;
}

function freeCells() {
  if (!plan || draft.tiles.length >= MAX_TILES) {
    return [];
  }

  const cols = Math.min(plan.columns, draft.columns);
  const out = [];
  for (let y = 0; y < plan.rows; y++) {
    for (let x = 0; x < cols; x++) {
      if (!draft.tiles.some((t) => x >= t.x && x < t.x + t.w && y >= t.y && y < t.y + t.h)) {
        out.push({ x, y });
      }
    }
  }

  return out;
}

function markWords(t) {
  return `${tileLabel(t)}: ${kindWords(t.kind)}, row ${t.y + 1}, column ${t.x + 1}, ${t.w} by ${t.h}`;
}

function tileMark(t) {
  const b = h("button", { type: "button", class: "owl-mark is-tile" });
  b.addEventListener("click", () => choose(t));
  b.addEventListener("keydown", (e) => keyOnTile(e, t));
  b.addEventListener("pointerdown", (e) => grab(e, t, "move"));
  return b;
}

function freeMark(x, y) {
  const b = h("button", { type: "button", class: "owl-mark is-free", "aria-label": `Add a tile at row ${y + 1}, column ${x + 1}` },
    h("span", { "aria-hidden": "true" }, "+"));
  b.addEventListener("click", () => addAt(x, y));
  return b;
}

/** The marks again: each tile where the picture has its cells, each free cell, in reading order for Tab. */
function drawMarks() {
  if (!view.marks) {
    return;
  }

  if (!plan) {
    view.marks.hidden = true;
    view.handle.hidden = true;
    drawRow();
    return;
  }

  view.marks.hidden = false;
  const focused = document.activeElement;
  const order = [];
  for (const t of draft.tiles) {
    let b = tileMarks.get(t);
    if (!b) {
      b = tileMark(t);
      tileMarks.set(t, b);
    }

    const box = boxOf(t.x, t.y, t.w, t.h);
    b.hidden = box === null;
    if (box) {
      put(b, box);
    }

    const on = t === chosen;
    b.classList.toggle("is-chosen", on);
    b.classList.toggle("is-wrong", problem !== null && problem.tile === t);
    b.setAttribute("aria-pressed", on ? "true" : "false");
    b.setAttribute("aria-label", markWords(t));
    b.title = tileLabel(t);
    order.push({ el: b, x: t.x, y: t.y });
  }

  // a mark that goes with the focus on it: the focus to the new row, not lost to the page
  let lost = false;
  for (const [t, b] of tileMarks) {
    if (!draft.tiles.includes(t)) {
      lost = lost || b === focused;
      tileMarks.delete(t);
      b.remove();
    }
  }

  const free = freeCells();
  const keys = new Set();
  for (const c of free) {
    const k = `${c.x},${c.y}`;
    keys.add(k);
    let b = freeMarks.get(k);
    if (!b) {
      b = freeMark(c.x, c.y);
      freeMarks.set(k, b);
    }

    put(b, boxOf(c.x, c.y, 1, 1));
    order.push({ el: b, x: c.x, y: c.y });
  }

  for (const [k, b] of freeMarks) {
    if (!keys.has(k)) {
      lost = lost || b === focused;
      freeMarks.delete(k);
      b.remove();
    }
  }

  order.sort((a, b) => a.y - b.y || a.x - b.x);
  const now = [...view.marks.children];
  if (order.length !== now.length || order.some((o, i) => o.el !== now[i])) {
    view.marks.append(...order.map((o) => o.el));
    if (focused && view.marks.contains(focused) && document.activeElement !== focused) {
      focused.focus({ preventScroll: true });
    }
  }

  const box = chosen ? boxOf(chosen.x, chosen.y, chosen.w, chosen.h) : null;
  view.handle.hidden = box === null;
  if (box) {
    view.handle.style.left = `${box[2] * scale}px`;
    view.handle.style.top = `${box[3] * scale}px`;
  }

  drawRow();
  if (lost) {
    view.row.focus({ preventScroll: true });
  }
}

function drawRow() {
  const full = draft.tiles.length >= MAX_TILES;
  const deep = rowsOf(draft.tiles) >= MAX_ROWS;
  busyButton(view.row, full || deep);
  if (full) {
    view.row.title = `A display lays out ${MAX_TILES} tiles at most.`;
  } else if (deep) {
    view.row.title = `A screen is ${MAX_ROWS} rows at most.`;
  } else {
    view.row.title = "";
  }
}

/** The focus on a tile's mark once it is drawn; on the chosen tile's form when the glass has no place for it yet. */
function focusTile(t) {
  const b = tileMarks.get(t);
  if (b && !b.hidden) {
    b.focus();
  } else if (side) {
    byId("tile-kind").focus();
  }
}

// -- laying it out ----------------------------------------------------------------------------

function choose(t) {
  if (chosen === t) {
    return;
  }

  chosen = t;
  drawSide();
  drawAll();
  say(`${tileLabel(t)}, row ${t.y + 1}, column ${t.x + 1}, is chosen: the arrow keys move it, with Shift they size it.`);
}

function letGo() {
  const t = chosen;
  chosen = null;
  drawSide();
  drawAll();
  if (t) {
    focusTile(t);
  }

  say("No tile is chosen.");
}

function keyOnTile(e, t) {
  const steps = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] };
  const step = steps[e.key];
  if (step) {
    e.preventDefault();
    if (chosen !== t) {
      choose(t);
    }

    if (e.shiftKey) {
      resize(t, t.w + step[0], t.h + step[1]);
    } else {
      move(t, step[0], step[1]);
    }

    return;
  }

  if (e.key === "Delete" || e.key === "Backspace") {
    e.preventDefault();
    takeAway(t);
  }
}

/** One cell over; a tile of the same size there changes places with it. */
function move(t, dx, dy) {
  const x = t.x + dx;
  const y = t.y + dy;
  if (fits(draft.tiles, draft.columns, x, y, t.w, t.h, [t])) {
    t.x = x;
    t.y = y;
  } else {
    const other = draft.tiles.find((o) => o !== t && o.w === t.w && o.h === t.h && o.x === t.x + dx * t.w && o.y === t.y + dy * t.h);
    if (!other) {
      say("No room there.");
      return false;
    }

    [other.x, other.y, t.x, t.y] = [t.x, t.y, other.x, other.y];
  }

  changed();
  say(`Row ${t.y + 1}, column ${t.x + 1}.`);
  return true;
}

function resize(t, w, hh) {
  if (w < 1 || hh < 1 || t.x + w > draft.columns || hh > MAX_HIGH || t.y + hh > MAX_ROWS) {
    say("It cannot be that size there.");
    return false;
  }

  if (!fits(draft.tiles, draft.columns, t.x, t.y, w, hh, [t])) {
    say("No room: another tile is in the way.");
    return false;
  }

  t.w = w;
  t.h = hh;
  changed();
  say(`${w} by ${hh} cells.`);
  return true;
}

function addAt(x, y) {
  if (draft.tiles.length >= MAX_TILES) {
    say(`A display lays out ${MAX_TILES} tiles at most.`);
    return;
  }

  let at = { x, y };
  if (!fits(draft.tiles, draft.columns, x, y, 1, 1, [])) {
    at = freeSpot(draft.tiles, draft.columns, 1, 1);
    if (!at) {
      say("No room for another tile.");
      return;
    }
  }

  const t = newTile(at.x, at.y);
  draft.tiles.push(t);
  chosen = t;
  drawSide();
  changed();
  focusTile(t);
  say(`${tileLabel(t)} is added at row ${t.y + 1}, column ${t.x + 1}.`);
}

function takeAway(t) {
  const label = tileLabel(t);
  draft.tiles = draft.tiles.filter((x) => x !== t);
  if (chosen === t) {
    chosen = null;
    drawSide();
  }

  changed();
  say(`${label} is taken away.`);
  const free = freeMarks.get(`${t.x},${t.y}`);
  if (free) {
    free.focus();
  } else {
    view.row.focus();
  }
}

/** Fewer columns: the tiles that no longer fit go to the first free cells, none wider than the grid. */
function setColumns(n) {
  draft.columns = n;
  const kept = [];
  for (const t of inReading(draft.tiles)) {
    t.w = Math.min(t.w, n);
    if (!fits(kept, n, t.x, t.y, t.w, t.h, [])) {
      const spot = freeSpot(kept, n, t.w, t.h);
      if (!spot) {
        continue;
      }

      t.x = spot.x;
      t.y = spot.y;
    }

    kept.push(t);
  }

  const lost = draft.tiles.length - kept.length;
  draft.tiles = kept;
  if (chosen && !kept.includes(chosen)) {
    chosen = null;
    drawSide();
  }

  changed();
  if (lost > 0) {
    say(`${fmt.count(lost, "tile")} did not fit and ${lost === 1 ? "is" : "are"} taken away.`);
  }
}

// -- dragging on the glass ----------------------------------------------------------------------

/** The cell under the pointer; under the glass, the row after the last. */
function cellUnder(e) {
  const r = view.face.getBoundingClientRect();
  const px = (e.clientX - r.left) / scale;
  const py = (e.clientY - r.top) / scale;
  let x = 0;
  for (let i = 1; i < plan.columns; i++) {
    if (px >= (plan.cells[i - 1][2] + plan.cells[i][0]) / 2) {
      x = i;
    }
  }

  let y = 0;
  for (let j = 1; j < plan.rows; j++) {
    if (py >= (plan.cells[(j - 1) * plan.columns][3] + plan.cells[j * plan.columns][1]) / 2) {
      y = j;
    }
  }

  if (py >= display.height) {
    y = plan.rows;
  }

  return { x, y };
}

function moveTarget(t, x, y) {
  const nx = Math.max(0, Math.min(draft.columns - t.w, x));
  const ny = Math.max(0, Math.min(MAX_ROWS - t.h, plan.rows, y));
  const target = { how: "move", x: nx, y: ny, w: t.w, h: t.h, ok: true, other: null };
  if (nx === t.x && ny === t.y) {
    target.how = "stay";
  } else if (!fits(draft.tiles, draft.columns, nx, ny, t.w, t.h, [t])) {
    target.other = draft.tiles.find((o) => o !== t && o.x === nx && o.y === ny && o.w === t.w && o.h === t.h) || null;
    target.how = target.other ? "swap" : "none";
    target.ok = target.other !== null;
  }

  return target;
}

function sizeTarget(t, c) {
  const w = Math.max(1, Math.min(draft.columns - t.x, c.x - t.x + 1));
  const hh = Math.max(1, Math.min(MAX_HIGH, MAX_ROWS - t.y, c.y - t.y + 1));
  return { how: "size", x: t.x, y: t.y, w, h: hh, ok: fits(draft.tiles, draft.columns, t.x, t.y, w, hh, [t]), other: null };
}

/** Where the tile would go: a ring on its cells, dashed when there is no room; under the glass, the new row lit. */
function drawGhost(target) {
  view.row.classList.remove("is-target");
  if (!target || target.how === "stay") {
    view.ghost.hidden = true;
    return;
  }

  const box = boxOf(target.x, target.y, target.w, target.h);
  if (!box) {
    view.ghost.hidden = true;
    view.row.classList.toggle("is-target", target.ok);
    return;
  }

  view.ghost.hidden = false;
  put(view.ghost, box);
  view.ghost.classList.toggle("is-no", !target.ok);
  view.ghost.firstChild.textContent = target.how === "size" ? `${target.w} × ${target.h}` : `row ${target.y + 1}, column ${target.x + 1}`;
}

function drop(t, target) {
  if (!target || target.how === "stay") {
    return;
  }

  if (!target.ok) {
    say("No room there.");
    return;
  }

  if (target.how === "size") {
    t.w = target.w;
    t.h = target.h;
    say(`${t.w} by ${t.h} cells.`);
  } else {
    if (target.other) {
      target.other.x = t.x;
      target.other.y = t.y;
    }

    t.x = target.x;
    t.y = target.y;
    say(`Row ${t.y + 1}, column ${t.x + 1}.`);
  }

  changed();
  // the keys go on with the tile the pointer left
  focusTile(t);
}

/** A tile taken by the pointer: moved to another place (how "move"), or sized by its corner (how "size"). */
function grab(e, t, how) {
  if (e.button !== 0 || !plan) {
    return;
  }

  const el = e.currentTarget;
  const from = { x: e.clientX, y: e.clientY };
  const at = cellUnder(e);
  const off = { x: at.x - t.x, y: at.y - t.y };
  let dragging = false;
  let target = null;
  el.setPointerCapture(e.pointerId);
  const onMove = (m) => {
    if (!dragging) {
      if (Math.hypot(m.clientX - from.x, m.clientY - from.y) < DRAG) {
        return;
      }

      dragging = true;
      view.face.classList.add("is-dragging");
      if (chosen !== t) {
        choose(t);
      }
    }

    const c = cellUnder(m);
    target = how === "size" ? sizeTarget(t, c) : moveTarget(t, c.x - off.x, c.y - off.y);
    drawGhost(target);
  };
  const onEnd = (u) => {
    el.removeEventListener("pointermove", onMove);
    el.removeEventListener("pointerup", onEnd);
    el.removeEventListener("pointercancel", onEnd);
    view.face.classList.remove("is-dragging");
    drawGhost(null);
    if (dragging && u.type === "pointerup") {
      drop(t, target);
    }
  };
  el.addEventListener("pointermove", onMove);
  el.addEventListener("pointerup", onEnd);
  el.addEventListener("pointercancel", onEnd);
}

// -- the chosen tile, beside the glass ----------------------------------------------------------

function drawSide() {
  if (!chosen || !draft.tiles.includes(chosen)) {
    chosen = null;
    side = null;
    fill(view.sideHead, "Tiles");
    view.count = h("p", { class: "mb-2" });
    view.add = h("button", { type: "button", class: "btn btn-outline-primary" }, icon("plus"), " Add a tile");
    view.add.addEventListener("click", () => {
      const at = freeSpot(draft.tiles, draft.columns, 1, 1);
      if (view.add.getAttribute("aria-disabled") === "true") {
        say(`A display lays out ${MAX_TILES} tiles at most.`);
      } else if (at) {
        addAt(at.x, at.y);
      } else {
        say("No room for another tile.");
      }
    });
    fill(view.side,
      view.count,
      h("p", { class: "owl-muted owl-small" }, "Choose a tile on the glass to change it, or drag it to another place; a free cell, marked +, adds one there."),
      h("p", { class: "owl-muted owl-small" },
        "The arrow keys move the chosen tile, and with Shift they size it; Delete takes it away, Esc lets it go. Its corner sizes it by the pointer."),
      view.add);
    syncCount();
    return;
  }

  fill(view.sideHead, "The chosen tile");
  side = tileForm(chosen);
  fill(view.side, side.el);
}

function syncCount() {
  if (side || !view.count) {
    return;
  }

  view.count.textContent = `${fmt.count(draft.tiles.length, "tile")}, of the ${MAX_TILES} a display lays out.`;
  busyButton(view.add, draft.tiles.length >= MAX_TILES);
}

/** The chosen tile's form: a change shows on the glass as it is made. */
function tileForm(t) {
  const kindSel = h("select", { class: "form-select", id: "tile-kind", "aria-describedby": "tile-kind-help" });
  const kindHelp = h("div", { class: "form-text", id: "tile-kind-help" });
  const thingSel = h("select", { class: "form-select", id: "tile-thing" });
  const valueSel = h("select", { class: "form-select", id: "tile-value" });
  const titleInput = h("input", { class: "form-control", id: "tile-title", maxlength: TITLE_LENGTH, autocomplete: "off", value: t.title,
    "aria-describedby": "tile-title-help tile-title-error" });
  const titleHelp = h("div", { class: "form-text", id: "tile-title-help" });
  const titleError = h("div", { class: "invalid-feedback", id: "tile-title-error" }, "Write what it says.");
  const minInput = h("input", { class: "form-control", id: "tile-min", type: "number", step: "any", value: t.min ?? "" });
  const maxInput = h("input", { class: "form-control", id: "tile-max", type: "number", step: "any", value: t.max ?? "",
    "aria-describedby": "tile-ends-error" });
  const endsError = h("div", { class: "invalid-feedback", id: "tile-ends-error" }, "Both ends, the lower smaller than the upper.");
  const hoursSel = h("select", { class: "form-select", id: "tile-hours" }, GRAPH_SPANS.map((x) => h("option", { value: x.hours }, x.words)));
  const wSel = h("select", { class: "form-select", id: "tile-w" });
  const hSel = h("select", { class: "form-select", id: "tile-h" },
    Array.from({ length: MAX_HIGH }, (_, i) => h("option", { value: i + 1 }, String(i + 1))));
  const where = h("span", { class: "owl-small owl-muted" });
  const arrows = [["left", "Move it left", -1, 0], ["up", "Move it up", 0, -1], ["down", "Move it down", 0, 1], ["right", "Move it right", 1, 0]]
    .map(([name, words, dx, dy]) => {
      const b = h("button", { type: "button", class: "btn btn-outline-secondary owl-icon-btn", "aria-label": words, title: words }, icon(name));
      b.addEventListener("click", () => {
        if (b.getAttribute("aria-disabled") !== "true") {
          move(t, dx, dy);
        }
      });
      return { b, dx, dy };
    });
  const away = h("button", { type: "button", class: "btn btn-outline-danger" }, icon("close"), " Take it away");
  away.addEventListener("click", () => takeAway(t));

  const valueBox = h("div", { class: "owl-editor-fields" },
    h("div", null, h("label", { class: "form-label", for: "tile-thing" }, "Controller"), thingSel),
    h("div", null, h("label", { class: "form-label", for: "tile-value" }, "Value"), valueSel));
  const endsBox = h("div", { class: "owl-editor-pair" },
    h("div", null, h("label", { class: "form-label", for: "tile-min" }, "The dial's lower end"), minInput),
    h("div", null, h("label", { class: "form-label", for: "tile-max" }, "Its upper end"), maxInput, endsError));
  const hoursBox = h("div", null, h("label", { class: "form-label", for: "tile-hours" }, "Span"), hoursSel);
  const el = h("form", { class: "owl-editor-form", "aria-labelledby": "side-head" },
    h("div", null, h("label", { class: "form-label", for: "tile-kind" }, "What it shows"), kindSel, kindHelp),
    valueBox,
    h("div", null, h("label", { class: "form-label", for: "tile-title" }, "Title"), titleInput, titleHelp, titleError),
    endsBox,
    hoursBox,
    h("fieldset", null,
      h("legend", { class: "form-label fs-6" }, "Size, in cells"),
      h("div", { class: "owl-editor-pair" },
        h("div", null, h("label", { class: "form-label", for: "tile-w" }, "Wide"), wSel),
        h("div", null, h("label", { class: "form-label", for: "tile-h" }, "High"), hSel))),
    h("fieldset", null,
      h("legend", { class: "form-label fs-6" }, "Place"),
      h("div", { class: "d-flex align-items-center flex-wrap gap-2" },
        h("div", { class: "btn-group", role: "group", "aria-label": "Move it" }, arrows.map((a) => a.b)),
        where)),
    h("div", null, away));
  el.addEventListener("submit", (e) => e.preventDefault());

  const me = { el, sync };
  const shows = () => SHOWS_VALUE.includes(t.kind);

  function fillKinds() {
    fill(kindSel, KINDS.map((k) => {
      const any = !SHOWS_VALUE.includes(k.id) || firstValue(k.id) !== null;
      return h("option", { value: k.id, disabled: !any && k.id !== t.kind }, any ? k.words : `${k.words}: none of your values is one`);
    }));
    kindSel.value = t.kind;
  }

  function fillThings() {
    const fit = (p) => offered(t.kind, p);
    const own = cards.get(thingId);
    const rest = [...cards.values()].filter((c) => c !== own && c.properties.some(fit))
      .sort((a, b) => a.thing.name.localeCompare(b.thing.name, fmt.LOCALE));
    const usable = own && own.properties.some(fit) ? [own, ...rest] : rest;
    const options = usable.map((c) => h("option", { value: c.thing.id }, c === own ? `${c.thing.name}, this display's` : c.thing.name));
    const here = Boolean(t.thing) && usable.some((c) => c.thing.id === t.thing);
    if (t.thing && !here) {
      // the tile's own controller, gone or with no value of this kind now: said as it stands, never chosen anew for the person
      const c = cards.get(t.thing);
      options.unshift(h("option", { value: "", disabled: true }, c ? `${c.thing.name}: no such value now` : "Its controller is no longer here"));
    } else if (options.length === 0) {
      options.push(h("option", { value: "" }, "No controller has a value of this kind"));
    }

    fill(thingSel, options);
    thingSel.value = here ? t.thing : "";
    fillValues();
  }

  function fillValues() {
    const c = cards.get(thingSel.value);
    const ps = c ? c.properties.filter((p) => offered(t.kind, p)) : [];
    const options = ps.map((p) => {
      const v = valueInfo(c.thing.id, p.driver, p.name);
      return h("option", { value: `${p.driver}.${p.name}` }, `${v.device}: ${v.value}`);
    });
    const now = `${t.driver}.${t.name}`;
    const has = t.thing === thingSel.value && ps.some((p) => `${p.driver}.${p.name}` === now);
    if (!has && t.driver && (t.thing === thingSel.value || thingSel.value === "")) {
      options.unshift(h("option", { value: "", disabled: true }, `${t.driver} ${t.name}: gone`));
    } else if (options.length === 0) {
      options.push(h("option", { value: "" }, "It has no value of this kind"));
    }

    fill(valueSel, options);
    valueSel.value = has ? now : "";
  }

  function showParts() {
    const k = KINDS.find((x) => x.id === t.kind);
    fill(kindHelp, k ? k.help : "");
    valueBox.hidden = !shows();
    endsBox.hidden = t.kind !== "gauge";
    hoursBox.hidden = t.kind !== "graph";
    titleInput.disabled = t.kind === "clock";
    showTitle();
  }

  function showTitle() {
    if (t.kind === "text") {
      fill(titleHelp, "What the tile says.");
      titleInput.placeholder = "";
    } else if (t.kind === "clock") {
      fill(titleHelp, "The clock shows no title.");
      titleInput.placeholder = "";
    } else {
      fill(titleHelp, "Left empty, the tile is named by its controller and value.");
      titleInput.placeholder = namedBy(t);
    }

    titleInput.classList.toggle("is-invalid", t.kind === "text" && t.title.trim() === "");
  }

  /** The value's controller's wiring, for the names of its devices: read once, then the lists again. */
  function named() {
    readWiring(t.thing).then(() => {
      if (side === me) {
        fillValues();
        showTitle();
        drawMarks();
      }
    });
  }

  function sync() {
    if (wSel.options.length !== draft.columns) {
      fill(wSel, Array.from({ length: draft.columns }, (_, i) => h("option", { value: i + 1 }, String(i + 1))));
    }

    wSel.value = String(t.w);
    hSel.value = String(t.h);
    where.textContent = `Row ${t.y + 1}, column ${t.x + 1}`;
    for (const a of arrows) {
      const x = t.x + a.dx;
      const y = t.y + a.dy;
      busyButton(a.b, x < 0 || y < 0 || x + t.w > draft.columns || y + t.h > MAX_ROWS);
    }

    showTitle();
  }

  kindSel.addEventListener("change", () => {
    t.kind = kindSel.value;
    if (shows()) {
      const p = propertyOf(t);
      if (!p || !offered(t.kind, p)) {
        const pick = firstValue(t.kind);
        if (pick) {
          t.thing = pick.thing;
          t.driver = pick.p.driver;
          t.name = pick.p.name;
        }
      }

      fillThings();
      named();
    }

    if (t.kind === "gauge" && (t.min === null || t.max === null || t.min >= t.max)) {
      [t.min, t.max] = endsOf(t);
      minInput.value = String(t.min);
      maxInput.value = String(t.max);
      maxInput.classList.remove("is-invalid");
    }

    if (t.kind === "graph" && !t.hours) {
      t.hours = 24;
    }

    hoursSel.value = String(t.hours || 24);
    showParts();
    changed();
    if (t.kind === "text" && t.title.trim() === "") {
      titleInput.focus();
    }
  });
  thingSel.addEventListener("change", () => {
    const pick = firstValue(t.kind, thingSel.value);
    if (pick) {
      t.thing = pick.thing;
      t.driver = pick.p.driver;
      t.name = pick.p.name;
    }

    fillValues();
    named();
    showTitle();
    changed();
  });
  valueSel.addEventListener("change", () => {
    const [driver, name] = valueSel.value.split(".");
    if (driver && name) {
      t.driver = driver;
      t.name = name;
    }

    showTitle();
    changed();
  });
  titleInput.addEventListener("input", () => {
    t.title = titleInput.value;
    changed();
  });
  const ends = () => {
    const lo = Number(minInput.value);
    const hi = Number(maxInput.value);
    const ok = minInput.value !== "" && maxInput.value !== "" && Number.isFinite(lo) && Number.isFinite(hi) && lo < hi;
    maxInput.classList.toggle("is-invalid", !ok);
    if (ok) {
      t.min = lo;
      t.max = hi;
      changed();
    }
  };
  minInput.addEventListener("input", ends);
  maxInput.addEventListener("input", ends);
  hoursSel.addEventListener("change", () => {
    t.hours = Number(hoursSel.value);
    changed();
  });
  wSel.addEventListener("change", () => {
    if (!resize(t, Number(wSel.value), t.h)) {
      sync();
    }
  });
  hSel.addEventListener("change", () => {
    if (!resize(t, t.w, Number(hSel.value))) {
      sync();
    }
  });

  fillKinds();
  if (shows()) {
    fillThings();
    named();
  }

  hoursSel.value = String(t.hours || 24);
  showParts();
  sync();
  return me;
}

// -- keeping it -------------------------------------------------------------------------------

async function save() {
  if (saving || !dirty()) {
    return;
  }

  const body = request(draft);
  if (body.name === "") {
    view.nameInput.classList.add("is-invalid");
    view.nameInput.focus();
    return;
  }

  if (problem) {
    const alert = byId("screen-problem");
    if (alert) {
      alert.focus();
    }

    say(problem.words);
    return;
  }

  saving = true;
  drawBar();
  try {
    if (!saved) {
      const made = await api.post("/api/dashboards", { name: body.name });
      try {
        saved = await api.put(`/api/dashboards/${made.id}`, body);
      } catch (e) {
        // refused: the empty dashboard made for it goes again, not left in the person's list
        try {
          await api.del(`/api/dashboards/${made.id}`);
        } catch {
          // it stays, empty, in the list of dashboards: the person can delete it there
        }
        throw e;
      }
    } else {
      saved = await api.put(`/api/dashboards/${saved.id}`, body);
    }
    if (display.dashboardId !== saved.id) {
      display = await api.put(path, { dashboardId: saved.id, timeZone: display.timeZone });
      screens = screens.map((v) => (v.thingId === thingId && v.device === device ? display : v));
    }

    draft.name = saved.name;
    view.nameInput.value = saved.name;
    base = formOf(copyOf(saved));
    elsewhere = false;
    moved = false;
    say("The screen is saved, and the display shows it.");
    send();
  } catch (e) {
    if (!(e instanceof ApiError) || e.status !== 401) {
      problem = { words: e.message, tile: tileNamed(e.message, body) };
    }
  } finally {
    saving = false;
    drawAll();
  }
}

/** The screen as a dashboard has it (null: the clock), the changes left out; the tile in the chosen one's place stays chosen. */
async function adopt(board) {
  const at = chosen ? { x: chosen.x, y: chosen.y } : null;
  saved = board;
  draft = board ? copyOf(board) : firstScreen();
  base = formOf(draft);
  chosen = at ? draft.tiles.find((t) => t.x === at.x && t.y === at.y) || null : null;
  problem = null;
  elsewhere = false;
  moved = false;
  view.nameInput.value = draft.name;
  view.nameInput.classList.remove("is-invalid");
  view.columns.value = String(draft.columns);
  await readWirings();
  drawSide();
  changed();
}

async function undo() {
  const board = saved ? await api.get(`/api/dashboards/${saved.id}`).catch(() => saved) : null;
  await adopt(board);
  say("The changes are left out: the screen is as it was saved.");
  later("display", readDisplay, 50);
}

// -- what happens elsewhere ----------------------------------------------------------------------

/** The display again: gone from its wiring, another size, set to another screen on another page. */
async function readDisplay() {
  try {
    screens = await api.get("/api/screens");
  } catch {
    return;
  }

  const v = screens.find((x) => x.thingId === thingId && x.device === device);
  if (!v) {
    away("This display is no longer in its controller's wiring.");
    return;
  }

  const resized = v.width !== display.width || v.height !== display.height || v.round !== display.round;
  display = v;
  if ((v.dashboardId || null) !== (saved ? saved.id : null)) {
    if (dirty()) {
      moved = true;
    } else {
      const board = v.dashboardId ? await api.get(`/api/dashboards/${v.dashboardId}`).catch(() => null) : null;
      await adopt(board);
    }
  }

  if (resized) {
    scale = 0;
    fitGlass();
  }

  drawAll();
  send();
}

/**
 * Its dashboard saved on another page: taken when this one has no changes, said when it has. Its content
 * tells, not its time: this page's own save comes back too, its time as the database keeps it.
 */
async function readSaved() {
  if (!saved) {
    return;
  }

  let now;
  try {
    now = await api.get(`/api/dashboards/${saved.id}`);
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) {
      later("display", readDisplay, 50);
    }

    return;
  }

  if (formOf(copyOf(now)) === base) {
    saved = now;
    return;
  }

  if (dirty()) {
    elsewhere = true;
    drawNotes();
    return;
  }

  await adopt(now);
}

async function readCards() {
  try {
    const list = await api.get("/api/things/cards");
    cards = new Map(list.map((x) => [x.thing.id, x]));
  } catch {
    return;
  }

  await readWirings();
  const card = cards.get(thingId);
  if (card) {
    buildsCard.show(card.thing);
  }

  drawAll();
}

function listen() {
  live.on("value", (e) => {
    if (!face || gone) {
      return;
    }

    if (e.thing === thingId) {
      face.value(e.driver, e.name, e.value, Date.parse(e.at));
    } else if (draft.tiles.some((t) => t.thing === e.thing && t.driver === e.driver && t.name === e.name)) {
      // another controller's value on the screen: the server sends it to this one, as the draft's answer has it
      later("draft", send, 2000);
    }
  });
  for (const kind of ["online", "offline"]) {
    live.on(kind, (e) => {
      if (e.thing === thingId) {
        later("draft", send, 300);
        later("cards", readCards, 1000);
      }
    });
  }

  for (const kind of ["wiring_taken", "removed"]) {
    live.on(kind, (e) => {
      if (e.thing === thingId) {
        wirings.delete(thingId);
        later("display", readDisplay, 300);
      }

      later("cards", readCards, 1000);
    });
  }

  live.on("screen", (e) => {
    if (e.thing === thingId && e.driver === device) {
      later("display", readDisplay, 300);
    }
  });
  live.on("dashboard", (e) => {
    if (saved && e.value === saved.id) {
      later("saved", readSaved, 400);
    }
  });
  live.on("build", (e) => {
    if (e.thing === thingId && !gone) {
      later("builds", () => buildsCard.heard(), 200);
    }
  });
  live.on("update", (e) => {
    if (e.thing === thingId && !gone) {
      buildsCard.heardUpdate(e);
    }
  });
  live.onAgain(() => {
    // the events of the gap are gone: all of it read again
    if (face) {
      face.again();
    }

    buildsCard.again();
    later("display", readDisplay, 100);
    later("saved", readSaved, 200);
  });
}

/** One call of a kind at a time, a little later: a burst of events does it once. */
function later(name, fn, ms) {
  clearTimeout(timers.get(name));
  timers.set(name, setTimeout(fn, ms));
}
