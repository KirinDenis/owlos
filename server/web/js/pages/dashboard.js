// A dashboard (dashboard.html?id=...[&edit=1][&kiosk=1]): a page of the
// person's own (docs/ARCHITECTURE.md 7) - tiles on a grid, each a value of
// one of their controllers (a number, a gauge, a graph, a switch), a text or
// the clock. The values change live. Edit lays the tiles out: choose a tile,
// then change it, move it (the arrow keys too) or take it away; a free cell
// adds one there. Nothing is kept until Save.
// Full screen is for a tablet on the wall: the tiles fill the screen and the
// screen stays awake.

import { h, fill, byId, icon } from "../dom.js";
import { api, ApiError } from "../api.js";
import * as fmt from "../format.js";
import * as live from "../live.js";
import { chart, sparkline, gauge, dayRange } from "../charts.js";
import { shell, title, say } from "../shell.js";
import { catalog } from "../catalog.js";
import { modal, ask } from "../dialog.js";
import { valueTile, waiting, historyHref } from "../tiles.js";

// The server's own limits of a dashboard (Domain.Dashboard).
const MAX_COLUMNS = 12;
const MAX_ROWS = 24;
const MAX_TILES = 48;
const DAY_POINTS = 96;
const GRAPH_POINTS = 120;
const KINDS = [
  { id: "value", words: "A value", help: "A number with its unit and its age, its day under it." },
  { id: "gauge", words: "A gauge", help: "A number on a dial between two ends you choose." },
  { id: "graph", words: "A graph", help: "A number's history over a span you choose." },
  { id: "switch", words: "A switch", help: "A value you set: a relay on and off, a level." },
  { id: "text", words: "A text", help: "A heading or a note of your own." },
  { id: "clock", words: "The clock", help: "The time and the date." },
];
// The kinds that show a value of a controller (Domain.TileKind.ShowsValue).
const SHOWS_VALUE = ["value", "gauge", "graph", "switch"];
const GRAPH_SPANS = [
  { hours: 1, words: "1 hour" },
  { hours: 6, words: "6 hours" },
  { hours: 24, words: "1 day" },
  { hours: 24 * 7, words: "1 week" },
  { hours: 24 * 30, words: "1 month" },
];

const query = new URLSearchParams(location.search);
const id = query.get("id") || "";
const main = byId("main");
let cat = null;
let board = null;
let draft = null;
let cards = new Map();
let wirings = new Map();
let series = new Map();
let elsewhere = false;
let picked = null;
let kiosk = false;
let wakeLock = null;
let gone = false;
const drawn = [];
const timers = new Map();
const view = {};

await shell("dashboard", "Dashboard", { dashboard: id });
await start();

async function start() {
  if (!/^[0-9a-f-]{36}$/i.test(id)) {
    away("No dashboard is chosen.");
    return;
  }

  try {
    cat = await catalog();
    board = await api.get(`/api/dashboards/${id}`);
    await loadValues();
    await loadSeries();
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) {
      away("This dashboard is not here: it may have been deleted.");
    } else if (!(e instanceof ApiError) || e.status !== 401) {
      fill(main, h("div", { class: "alert alert-danger" }, e.message));
    }

    return;
  }

  build();
  if (query.get("edit") === "1") {
    edit();
  } else {
    draw();
  }

  if (query.get("kiosk") === "1") {
    enterKiosk(false);
  }

  listen();
}

function away(text) {
  gone = true;
  fill(main,
    h("div", { class: "alert alert-warning" }, text),
    h("a", { class: "btn btn-outline-primary", href: "/" }, "All controllers"));
}

// -- reading -------------------------------------------------------------------------------

/** Every controller of mine with its values; the wirings of those the dashboard shows (for the devices' and values' names). */
async function loadValues() {
  const list = await api.get("/api/things/cards");
  cards = new Map(list.map((c) => [c.thing.id, c]));
  const shown = [...new Set(tilesNow().filter((t) => t.thing && cards.has(t.thing)).map((t) => t.thing))];
  const missing = shown.filter((t) => !wirings.has(t));
  const got = await Promise.all(missing.map((t) => api.get(`/api/things/${t}/wiring`).catch(() => null)));
  missing.forEach((t, i) => wirings.set(t, got[i]));
}

/**
 * The series the tiles need: one call per controller and span (the day under
 * each value; each graph's own span). again: read them all anew (the time moved
 * on); otherwise only those not read yet (a tile just added).
 */
async function loadSeries(again = true) {
  const groups = new Map();
  for (const t of tilesNow()) {
    if (!t.thing || !cards.has(t.thing) || t.kind === "gauge") {
      continue;
    }

    const hours = t.kind === "graph" ? t.hours : 24;
    const points = t.kind === "graph" ? GRAPH_POINTS : DAY_POINTS;
    groups.set(`${t.thing}|${hours}|${points}`, { thing: t.thing, hours, points });
  }

  const keys = [...groups.keys()].filter((k) => again || !series.has(k));
  const got = await Promise.all(keys.map((k) => {
    const g = groups.get(k);
    return api.get(`/api/things/${g.thing}/series?hours=${g.hours}&points=${g.points}`).catch(() => []);
  }));
  const to = new Date();
  const next = again ? new Map() : series;
  keys.forEach((k, i) => {
    const g = groups.get(k);
    next.set(k, { from: new Date(to.getTime() - g.hours * 3600000), to, lines: new Map(got[i].map((x) => [`${x.driver}.${x.name}`, x])) });
  });
  series = next;
}

function tilesNow() {
  return (draft || board).tiles;
}

function seriesOf(t) {
  const hours = t.kind === "graph" ? t.hours : 24;
  const points = t.kind === "graph" ? GRAPH_POINTS : DAY_POINTS;
  return series.get(`${t.thing}|${hours}|${points}`) || null;
}

/** The value a tile shows: its controller's card and property, the driver's word on it, its name for people. */
function valueOf(t) {
  const c = t.thing ? cards.get(t.thing) : null;
  const p = c ? c.properties.find((x) => x.driver === t.driver && x.name === t.name) : null;
  if (!c || !p) {
    return null;
  }

  const w = wirings.get(t.thing);
  const dev = w ? w.devices.find((d) => d.id === t.driver) : null;
  const drv = dev ? cat.driver(dev.driver) : null;
  const meta = drv ? drv.values.find((v) => v.name === t.name) || null : null;
  const valueWords = meta ? meta.title : t.name;
  return { card: c, p, meta, label: t.title || `${c.thing.name} · ${defaultName(dev, drv, t, valueWords)}`, valueWords };
}

/**
 * A tile's name when the person gave none: its device, and the value too when
 * the device has several - "Pump", "Air temperature" (after its controller's name).
 */
function defaultName(dev, drv, t, valueWords) {
  const device = dev ? dev.title || dev.id : t.driver;
  const several = drv ? drv.values.filter((v) => v.name !== "state").length > 1 : true;
  if (!several) {
    return device;
  }

  // "Temperature" goes small after the device; "CO2" keeps its capitals.
  const value = /^[A-Z][a-z]/.test(valueWords) ? valueWords[0].toLowerCase() + valueWords.slice(1) : valueWords;
  return `${device} ${value}`;
}

// -- the page --------------------------------------------------------------------------------

function build() {
  view.bar = h("div", { class: "owl-board-bar" });
  view.note = h("div");
  view.tools = h("div", { class: "owl-board-tools" });
  view.board = h("div", { class: "owl-board" });
  view.leave = h("button", { type: "button", class: "btn btn-sm btn-secondary owl-kiosk-leave", hidden: true }, "Leave full screen");
  view.leave.addEventListener("click", leaveKiosk);
  fill(main, view.bar, view.note, view.tools, view.board, view.leave,
    h("p", { id: "board-pick-help", class: "visually-hidden" }, "The arrow keys move the chosen tile; Delete takes it away."));
}

function draw() {
  const d = draft || board;
  title(d.name);
  drawBar();
  drawBoard();
}

function drawBar() {
  if (!draft) {
    const editButton = h("button", { type: "button", class: "btn btn-outline-primary" }, icon("edit"), " Edit");
    editButton.addEventListener("click", edit);
    const full = h("button", { type: "button", class: "btn btn-outline-secondary" }, icon("full"), " Full screen");
    full.addEventListener("click", () => enterKiosk(true));
    fill(view.bar,
      h("p", { class: "owl-muted m-0 me-auto" }, board.tiles.length === 0 ? "Nothing on it yet." : fmt.count(board.tiles.length, "tile")),
      editButton, full);
    fill(view.note);
    fill(view.tools);
    return;
  }

  const nameInput = h("input", { class: "form-control", id: "board-name", value: draft.name, maxlength: 40, autocomplete: "off",
    "aria-describedby": "board-name-error" });
  const nameError = h("div", { class: "invalid-feedback", id: "board-name-error" }, "Give it a name.");
  nameInput.addEventListener("input", () => {
    draft.name = nameInput.value;
    nameInput.classList.remove("is-invalid");
  });
  const cols = h("select", { class: "form-select", id: "board-columns" },
    Array.from({ length: MAX_COLUMNS }, (_, i) => h("option", { value: i + 1, selected: i + 1 === draft.columns }, String(i + 1))));
  cols.addEventListener("change", () => setColumns(Number(cols.value)));
  const add = h("button", { type: "button", class: "btn btn-outline-primary", disabled: draft.tiles.length >= MAX_TILES }, icon("plus"), " Add a tile");
  add.addEventListener("click", () => tileDialog(null, null));
  const save = h("button", { type: "button", class: "btn btn-primary" }, "Save");
  save.addEventListener("click", saveDraft);
  const cancel = h("button", { type: "button", class: "btn btn-outline-secondary" }, "Cancel");
  cancel.addEventListener("click", () => {
    draft = null;
    picked = null;
    dropEditFromAddress();
    draw();
    say("The changes are left out.");
  });
  const remove = h("button", { type: "button", class: "btn btn-outline-danger" }, "Delete the dashboard");
  remove.addEventListener("click", removeBoard);
  fill(view.bar,
    h("div", { class: "owl-board-field" }, h("label", { class: "form-label", for: "board-name" }, "Name"), nameInput, nameError),
    h("div", { class: "owl-board-field is-narrow" }, h("label", { class: "form-label", for: "board-columns" }, "Columns"), cols),
    add,
    h("div", { class: "ms-auto d-flex gap-2 flex-wrap" }, remove, cancel, save));
  fill(view.note, elsewhere
    ? h("div", { class: "alert alert-warning mt-3 mb-0" }, "This dashboard was saved from another page meanwhile: saving now writes over that.")
    : null);
  drawTools();
}

/** The chosen tile's tools, above the grid: its name, Change, the four moves, Take away. */
function drawTools() {
  if (!draft) {
    fill(view.tools);
    return;
  }

  if (!picked || !draft.tiles.includes(picked)) {
    picked = null;
    fill(view.tools, h("p", { class: "owl-muted owl-small m-0" },
      "Choose a tile to change, move or take it away, or a free cell to add a tile there. Nothing is kept until Save."));
    return;
  }

  const t = picked;
  const d = draft;
  const label = tileLabel(t);
  const arrow = (iconName, words, dx, dy, disabled) => {
    const b = h("button", { type: "button", class: "btn btn-outline-secondary owl-icon-btn", "aria-label": words, title: words, disabled }, icon(iconName));
    b.addEventListener("click", () => move(t, dx, dy, words));
    return b;
  };
  const change = h("button", { type: "button", class: "btn btn-outline-primary" }, icon("edit"), " Change");
  change.addEventListener("click", () => tileDialog(t, null));
  const away = h("button", { type: "button", class: "btn btn-outline-danger" }, icon("close"), " Take away");
  away.addEventListener("click", () => takeAway(t));
  fill(view.tools, h("div", { class: "owl-board-picked", role: "group", "aria-label": `The chosen tile: ${label}` },
    h("span", { class: "owl-board-picked-name text-truncate" }, label),
    change,
    h("div", { class: "btn-group", role: "group", "aria-label": "Move it" },
      arrow("left", "Move left", -1, 0, t.x === 0),
      arrow("right", "Move right", 1, 0, t.x + t.w >= d.columns),
      arrow("up", "Move up", 0, -1, t.y === 0),
      arrow("down", "Move down", 0, 1, t.y + t.h >= MAX_ROWS)),
    away));
}

function drawBoard() {
  const d = draft || board;
  drawn.length = 0;
  const rows = Math.max(1, ...d.tiles.map((t) => t.y + t.h)) + (draft ? 1 : 0);
  view.board.style.setProperty("--cols", String(d.columns));
  view.board.style.setProperty("--rows", String(Math.min(MAX_ROWS, rows)));
  view.board.classList.toggle("is-editing", Boolean(draft));
  const cells = [];
  const sorted = d.tiles.slice().sort((a, b) => a.y - b.y || a.x - b.x);
  for (const t of sorted) {
    cells.push(cell(t));
  }

  if (draft) {
    // The free cells, each a button: a new tile there.
    for (let y = 0; y < Math.min(MAX_ROWS, rows); y++) {
      for (let x = 0; x < d.columns; x++) {
        if (!d.tiles.some((t) => x >= t.x && x < t.x + t.w && y >= t.y && y < t.y + t.h)) {
          // A free cell is for the pointer; the keyboard has Add a tile (the first free cells, then the arrows).
          const free = h("button", { type: "button", class: "owl-board-free", "aria-label": `Add a tile in row ${y + 1}, column ${x + 1}`,
            tabindex: "-1", disabled: d.tiles.length >= MAX_TILES }, icon("plus"));
          place(free, { x, y, w: 1, h: 1 });
          free.addEventListener("click", () => tileDialog(null, { x, y }));
          cells.push(free);
        }
      }
    }
  }

  if (d.tiles.length === 0 && !draft) {
    const start = h("button", { type: "button", class: "btn btn-primary" }, icon("edit"), " Add its first tiles");
    start.addEventListener("click", edit);
    fill(view.board, h("div", { class: "owl-board-empty" },
      h("p", null, "A dashboard shows what you choose of all your controllers: a number, a gauge, a graph, a switch, a text, the clock."),
      start));
    return;
  }

  fill(view.board, cells);
}

function place(el, t) {
  el.style.setProperty("--x", String(t.x + 1));
  el.style.setProperty("--y", String(t.y + 1));
  el.style.setProperty("--w", String(t.w));
  el.style.setProperty("--h", String(t.h));
}

/** One tile on the grid: what it shows, and when editing, its own bar to change, move or take it away. */
function cell(t) {
  const box = h("div", { class: `owl-board-cell is-${t.kind}` });
  place(box, t);
  const inner = h("div", { class: "owl-board-tile" });
  // While the tiles are laid out they are pictures only: a switch is not turned by a slip of the hand.
  inner.inert = Boolean(draft);
  box.append(inner);
  const one = { t, box, inner, draw: () => {} };
  drawTile(one);
  drawn.push(one);
  if (draft) {
    // Laying out, the whole tile is one button: chosen, its tools are above the grid.
    const pick = h("button", { type: "button", class: "owl-board-pick", "aria-label": tileLabel(t), "aria-pressed": String(t === picked),
      "aria-describedby": "board-pick-help" });
    pick.addEventListener("click", () => {
      picked = t === picked ? null : t;
      drawBoard();
      drawTools();
      focusPick(t);
    });
    pick.addEventListener("dblclick", () => {
      picked = t;
      tileDialog(t, null);
    });
    pick.addEventListener("keydown", (e) => {
      const moves = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] };
      if (moves[e.key]) {
        // Moved by its keys, the focus stays on the tile.
        e.preventDefault();
        picked = t;
        move(t, moves[e.key][0], moves[e.key][1]);
      } else if (e.key === "Delete") {
        e.preventDefault();
        takeAway(t);
      } else if (e.key === "Escape" && picked === t) {
        e.preventDefault();
        picked = null;
        drawBoard();
        drawTools();
        focusPick(t);
      }
    });
    box.classList.toggle("is-picked", t === picked);
    box.append(pick);
  }

  return box;
}

function drawTile(one) {
  const t = one.t;
  if (t.kind === "text") {
    fill(one.inner, h("div", { class: "owl-board-text" }, t.title));
    return;
  }

  if (t.kind === "clock") {
    const time = h("div", { class: "owl-board-clock owl-num" });
    const date = h("div", { class: "owl-board-date" });
    one.draw = () => {
      const now = new Date();
      fill(time, fmt.clock(now));
      fill(date, now.toLocaleDateString(fmt.LOCALE, { weekday: "long", day: "numeric", month: "long" }));
    };
    one.draw();
    fill(one.inner, h("div", { class: "owl-board-clock-box", role: "timer", "aria-label": "The time" }, time, date));
    return;
  }

  const v = valueOf(t);
  if (!v) {
    fill(one.inner, h("div", { class: "owl-tile owl-board-gone" },
      h("div", { class: "owl-tile-label" }, h("span", { class: "owl-tile-name" }, t.title || `${t.driver}.${t.name}`)),
      h("p", { class: "owl-muted m-0" }, cards.has(t.thing) ? "Its controller has no such value now." : "Its controller is no longer here.")));
    return;
  }

  if (t.kind === "gauge") {
    const label = h("div", { class: "owl-tile-label" });
    const dial = h("div", { class: "owl-gauge-box" });
    one.draw = (flash) => {
      const p = v.p;
      fill(label, h("span", { class: "owl-tile-name" }, v.label),
        h("span", { class: "owl-num owl-age", title: fmt.full(p.reportedAt) }, fmt.ago(p.reportedAt)));
      fill(dial, gauge(p.value, t.min, t.max, p.unit, v.label));
      one.inner.firstElementChild.classList.toggle("owl-stale", !v.card.thing.online);
      if (flash) {
        dial.firstElementChild.classList.add("owl-flash");
      }
    };
    fill(one.inner, h("div", { class: "owl-tile owl-gauge-tile" }, label, dial));
    one.draw(false);
    return;
  }

  if (t.kind === "graph") {
    const label = h("div", { class: "owl-tile-label" });
    const graph = h("div", { class: "owl-board-graph" });
    const foot = h("div", { class: "owl-tile-foot" });
    const spanWords = (GRAPH_SPANS.find((x) => x.hours === t.hours) || { words: `${t.hours} hours` }).words;
    one.draw = () => {
      const p = v.p;
      const sr = seriesOf(t);
      const line = sr ? sr.lines.get(`${t.driver}.${t.name}`) || null : null;
      fill(label, h("a", { class: "owl-tile-name", href: historyHref(t.thing, p) }, v.label), h("span", { class: "owl-muted" }, spanWords));
      const from = sr ? sr.from : new Date(Date.now() - t.hours * 3600000);
      const to = sr ? sr.to : new Date();
      // As many times and numbers on its axes as its size has room for.
      const wide = (view.board.clientWidth * t.w) / (draft || board).columns;
      const ticks = { xTicks: Math.max(2, Math.min(6, Math.floor(wide / 110))), yTicks: t.h <= 1 ? 2 : t.h === 2 ? 3 : 4 };
      fill(graph, t.w >= 2 ? chart(line, from, to, { label: `${v.label}, ${spanWords}`, step: (t.hours * 3600000) / GRAPH_POINTS, ...ticks })
        : sparkline(line, from, to, null, v.label));
      const r = p.type === "bool" ? null : dayRange(line);
      fill(foot, r ? `${fmt.number(r.min, p.unit)} to ${fmt.number(r.max, p.unit)} ${fmt.unit(p.unit)}` : "");
      one.inner.firstElementChild.classList.toggle("owl-stale", !v.card.thing.online);
    };
    fill(one.inner, h("div", { class: "owl-tile owl-graph-tile" }, label, graph, t.w >= 2 ? null : foot));
    one.draw();
    return;
  }

  const tile = valueTile(v.p, v.meta, {
    thingId: t.thing,
    label: v.label,
    control: t.kind === "switch",
    online: () => v.card.thing.online,
    series: () => {
      const sr = seriesOf(t);
      return sr ? sr.lines.get(`${t.driver}.${t.name}`) || null : null;
    },
    from: () => (seriesOf(t) ? seriesOf(t).from : new Date(Date.now() - 86400000)),
    to: () => (seriesOf(t) ? seriesOf(t).to : new Date()),
  });
  one.draw = (flash) => tile.draw(flash);
  fill(one.inner, tile.box);
  tile.draw(false);
}

/** Redraws the tiles of one value, or of one controller (its state), or every tile. */
function redraw(test, flash = false) {
  for (const one of drawn) {
    if (test(one.t)) {
      one.draw(flash);
    }
  }
}

// -- editing ---------------------------------------------------------------------------------

function edit() {
  draft = JSON.parse(JSON.stringify(board));
  elsewhere = false;
  picked = null;
  const q = new URLSearchParams(location.search);
  q.set("edit", "1");
  history.replaceState(null, "", `?${q}`);
  draw();
  const first = byId("board-name");
  if (first) {
    first.focus();
  }
}

function dropEditFromAddress() {
  const q = new URLSearchParams(location.search);
  q.delete("edit");
  history.replaceState(null, "", `?${q}`);
}

/** A tile's name as the edit tools say it. */
function tileLabel(t) {
  const v = valueOf(t);
  if (v) {
    return v.label;
  }

  if (t.kind === "clock") {
    return "The clock";
  }

  return t.title || `${t.driver}.${t.name}`;
}

function takeAway(t) {
  const label = tileLabel(t);
  draft.tiles = draft.tiles.filter((x) => x !== t);
  if (picked === t) {
    picked = null;
  }

  draw();
  say(`${label} is taken away.`);
  const add = [...view.bar.querySelectorAll("button")].find((b) => b.textContent.includes("Add a tile"));
  if (add) {
    add.focus();
  }
}

/** The focus back on a tile after the grid is drawn again. */
function focusPick(t) {
  const again = drawn.find((o) => o.t === t);
  const pick = again ? again.box.querySelector(".owl-board-pick") : null;
  if (pick) {
    pick.focus();
  }
}

function fits(tiles, cols, x, y, w, hh, skip) {
  if (x < 0 || y < 0 || x + w > cols || y + hh > MAX_ROWS) {
    return false;
  }

  return tiles.every((o) => skip.includes(o) || x + w <= o.x || o.x + o.w <= x || y + hh <= o.y || o.y + o.h <= y);
}

function freeSpot(tiles, cols, w, hh, skip = []) {
  for (let y = 0; y + hh <= MAX_ROWS; y++) {
    for (let x = 0; x + w <= cols; x++) {
      if (fits(tiles, cols, x, y, w, hh, skip)) {
        return { x, y };
      }
    }
  }

  return null;
}

/** One cell over; a tile of the same size there changes places with it. by: the tools' button that moved it, when one did. */
function move(t, dx, dy, by = null) {
  const x = t.x + dx;
  const y = t.y + dy;
  const d = draft;
  if (fits(d.tiles, d.columns, x, y, t.w, t.h, [t])) {
    t.x = x;
    t.y = y;
  } else {
    const other = d.tiles.find((o) => o !== t && o.w === t.w && o.h === t.h && o.x === t.x + dx * t.w && o.y === t.y + dy * t.h);
    if (!other) {
      say("No room there.");
      return;
    }

    [other.x, other.y, t.x, t.y] = [t.x, t.y, other.x, other.y];
  }

  draw();
  say(`Row ${t.y + 1}, column ${t.x + 1}.`);
  // The focus follows the tile: on the same tool, or on the tile itself.
  const b = by ? [...view.tools.querySelectorAll("button")].find((x) => x.title === by && !x.disabled) : null;
  if (b) {
    b.focus();
  } else {
    focusPick(t);
  }
}

/** Fewer columns: the tiles that no longer fit go to the first free cells, none wider than the grid. */
function setColumns(n) {
  const d = draft;
  d.columns = n;
  const sorted = d.tiles.slice().sort((a, b) => a.y - b.y || a.x - b.x);
  const kept = [];
  for (const t of sorted) {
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

  const lost = d.tiles.length - kept.length;
  d.tiles = kept;
  draw();
  if (lost > 0) {
    say(`${fmt.count(lost, "tile")} did not fit and ${lost === 1 ? "is" : "are"} taken away.`);
  }
}

/** The dialog of one tile: what it shows, its value, its title, its size. tile null: a new one (at a free cell, when one was chosen). */
function tileDialog(tile, at) {
  const d = draft;
  const isNew = tile === null;
  const t = isNew ? { kind: "value", x: at ? at.x : 0, y: at ? at.y : 0, w: 1, h: 1, title: "", thing: null, driver: "", name: "", min: null, max: null, hours: 24 }
    : { ...tile };
  const dlg = modal(isNew ? "Add a tile" : "Change the tile", { form: true });
  const kindSel = h("select", { class: "form-select", id: "tile-kind" }, KINDS.map((k) => h("option", { value: k.id, selected: k.id === t.kind }, k.words)));
  const kindHelp = h("div", { class: "form-text", id: "tile-kind-help" });
  kindSel.setAttribute("aria-describedby", "tile-kind-help");
  const thingSel = h("select", { class: "form-select", id: "tile-thing" });
  const valueSel = h("select", { class: "form-select", id: "tile-value" });
  const valueError = h("div", { class: "invalid-feedback", id: "tile-value-error" });
  valueSel.setAttribute("aria-describedby", "tile-value-error");
  const titleInput = h("input", { class: "form-control", id: "tile-title", maxlength: 80, autocomplete: "off", value: t.title });
  const titleHelp = h("div", { class: "form-text", id: "tile-title-help" });
  const titleError = h("div", { class: "invalid-feedback", id: "tile-title-error" });
  titleInput.setAttribute("aria-describedby", "tile-title-help tile-title-error");
  const minInput = h("input", { class: "form-control", id: "tile-min", type: "number", step: "any", value: t.min ?? "" });
  const maxInput = h("input", { class: "form-control", id: "tile-max", type: "number", step: "any", value: t.max ?? "" });
  const endsError = h("div", { class: "invalid-feedback", id: "tile-ends-error" });
  maxInput.setAttribute("aria-describedby", "tile-ends-error");
  const hoursSel = h("select", { class: "form-select", id: "tile-hours" },
    GRAPH_SPANS.map((x) => h("option", { value: x.hours, selected: x.hours === (t.hours || 24) }, x.words)));
  const wSel = h("select", { class: "form-select", id: "tile-w" });
  const hSel = h("select", { class: "form-select", id: "tile-h" },
    [1, 2, 3, 4, 5, 6].map((n) => h("option", { value: n, selected: n === t.h }, String(n))));
  const sizeError = h("div", { class: "invalid-feedback", id: "tile-size-error" });
  hSel.setAttribute("aria-describedby", "tile-size-error");
  const valueBox = h("div", { class: "row g-3 mb-3" },
    h("div", { class: "col-sm-6" }, h("label", { class: "form-label", for: "tile-thing" }, "Controller"), thingSel),
    h("div", { class: "col-sm-6" }, h("label", { class: "form-label", for: "tile-value" }, "Value"), valueSel, valueError));
  const endsBox = h("div", { class: "row g-3 mb-3" },
    h("div", { class: "col-6" }, h("label", { class: "form-label", for: "tile-min" }, "The dial's lower end"), minInput),
    h("div", { class: "col-6" }, h("label", { class: "form-label", for: "tile-max" }, "Its upper end"), maxInput, endsError));
  const hoursBox = h("div", { class: "mb-3" }, h("label", { class: "form-label", for: "tile-hours" }, "Span"), hoursSel);

  const kindNow = () => kindSel.value;
  const shows = () => SHOWS_VALUE.includes(kindNow());
  const suits = (p) => {
    switch (kindNow()) {
      case "gauge":
        return p.type === "int" || p.type === "float";
      case "graph":
        return p.type !== "text";
      case "switch":
        return p.access === "write";
      default:
        return true;
    }
  };
  // A value a tile can show: a device's own (not the controller's sys, not a device's state) of a kind that suits it.
  const offered = (p) => p.driver !== "sys" && p.name !== "state" && suits(p);
  const things = [...cards.values()].sort((a, b) => a.thing.name.localeCompare(b.thing.name, fmt.LOCALE));
  // The names of a controller's devices and values are in its wiring: read once it is chosen.
  const withWiring = async (thing) => {
    if (thing && !wirings.has(thing)) {
      wirings.set(thing, await api.get(`/api/things/${thing}/wiring`).catch(() => null));
      if (thingSel.value === thing) {
        fillValues();
      }
    }
  };
  const fillThings = () => {
    const chosen = thingSel.value || t.thing || "";
    const usable = things.filter((c) => c.properties.some(offered));
    fill(thingSel, usable.length === 0 ? h("option", { value: "" }, "No controller has a value of this kind")
      : usable.map((c) => h("option", { value: c.thing.id, selected: c.thing.id === chosen }, c.thing.name)));
    fillValues();
  };
  const fillValues = () => {
    const c = cards.get(thingSel.value);
    withWiring(thingSel.value);
    const chosen = valueSel.value || (t.thing === thingSel.value ? `${t.driver}.${t.name}` : "");
    const ps = c ? c.properties.filter(offered) : [];
    fill(valueSel, ps.length === 0 ? h("option", { value: "" }, "It has no value of this kind")
      : ps.map((p) => {
        const v = valueOf({ thing: c.thing.id, driver: p.driver, name: p.name, title: "" });
        const w = wirings.get(c.thing.id);
        const dev = w ? w.devices.find((x) => x.id === p.driver) : null;
        const words = `${dev ? dev.title || dev.id : p.driver}: ${v ? v.valueWords : p.name}`;
        return h("option", { value: `${p.driver}.${p.name}`, selected: `${p.driver}.${p.name}` === chosen }, words);
      }));
    showTitleHelp();
  };
  const showTitleHelp = () => {
    if (kindNow() === "text") {
      fill(titleHelp, "What the tile says.");
      titleInput.placeholder = "";
    } else if (kindNow() === "clock") {
      fill(titleHelp, "The clock shows no title.");
      titleInput.placeholder = "";
    } else {
      const [driver, name] = (valueSel.value || ".").split(".");
      const v = valueOf({ thing: thingSel.value, driver, name, title: "" });
      fill(titleHelp, "Left empty, the tile is named by its controller and value.");
      titleInput.placeholder = v ? v.label : "";
    }
  };
  const fillWidths = () => {
    const chosen = Number(wSel.value) || t.w;
    fill(wSel, Array.from({ length: d.columns }, (_, i) => h("option", { value: i + 1, selected: i + 1 === Math.min(chosen, d.columns) }, String(i + 1))));
  };
  const showParts = () => {
    const k = KINDS.find((x) => x.id === kindNow());
    fill(kindHelp, k ? k.help : "");
    valueBox.hidden = !shows();
    endsBox.hidden = kindNow() !== "gauge";
    hoursBox.hidden = kindNow() !== "graph";
    titleInput.disabled = kindNow() === "clock";
    if (shows()) {
      fillThings();
    }

    showTitleHelp();
  };
  kindSel.addEventListener("change", showParts);
  thingSel.addEventListener("change", () => {
    valueSel.value = "";
    fillValues();
  });
  valueSel.addEventListener("change", showTitleHelp);

  const ok = h("button", { type: "submit", class: "btn btn-primary" }, isNew ? "Add it" : "Change it");
  const cancel = h("button", { type: "button", class: "btn btn-outline-secondary", "data-bs-dismiss": "modal" }, "Cancel");
  fill(dlg.body,
    h("div", { class: "mb-3" }, h("label", { class: "form-label", for: "tile-kind" }, "What it shows"), kindSel, kindHelp),
    valueBox,
    h("div", { class: "mb-3" }, h("label", { class: "form-label", for: "tile-title" }, "Title"), titleInput, titleHelp, titleError),
    endsBox,
    hoursBox,
    h("fieldset", null,
      h("legend", { class: "form-label fs-6" }, "Size, in cells"),
      h("div", { class: "row g-3" },
        h("div", { class: "col-6" }, h("label", { class: "form-label", for: "tile-w" }, "Wide"), wSel),
        h("div", { class: "col-6" }, h("label", { class: "form-label", for: "tile-h" }, "High"), hSel, sizeError))));
  fill(dlg.foot, cancel, ok);
  fillWidths();
  showParts();

  const wrong = (input, errorEl, words) => {
    input.classList.add("is-invalid");
    fill(errorEl, words);
    input.focus();
  };
  dlg.form.addEventListener("submit", (e) => {
    e.preventDefault();
    for (const el of [valueSel, titleInput, maxInput, hSel]) {
      el.classList.remove("is-invalid");
    }

    const kind = kindNow();
    const next = { kind, x: t.x, y: t.y, w: Number(wSel.value), h: Number(hSel.value), title: titleInput.value.trim(),
      thing: null, driver: "", name: "", min: null, max: null, hours: 0 };
    if (shows()) {
      const [driver, name] = (valueSel.value || ".").split(".");
      if (!thingSel.value || !driver || !name) {
        wrong(valueSel, valueError, "Choose the value it shows.");
        return;
      }

      next.thing = thingSel.value;
      next.driver = driver;
      next.name = name;
    }

    if (kind === "text" && next.title === "") {
      wrong(titleInput, titleError, "Write what it says.");
      return;
    }

    if (kind === "clock") {
      next.title = "";
    }

    if (kind === "gauge") {
      const lo = Number(minInput.value);
      const hi = Number(maxInput.value);
      if (minInput.value === "" || maxInput.value === "" || !Number.isFinite(lo) || !Number.isFinite(hi) || lo >= hi) {
        wrong(maxInput, endsError, "Both ends, the lower smaller than the upper.");
        return;
      }

      next.min = lo;
      next.max = hi;
    }

    if (kind === "graph") {
      next.hours = Number(hoursSel.value);
    }

    // Its place: where it is if it fits there, else the first free cells.
    const others = isNew ? d.tiles : d.tiles.filter((o) => o !== tile);
    if (!fits(others, d.columns, next.x, next.y, next.w, next.h, [])) {
      const spot = freeSpot(others, d.columns, next.w, next.h);
      if (!spot) {
        wrong(hSel, sizeError, "No room for a tile this big: make it smaller, or take another away.");
        return;
      }

      next.x = spot.x;
      next.y = spot.y;
    }

    if (isNew) {
      d.tiles.push(next);
    } else {
      Object.assign(tile, next);
    }

    dlg.close();
    const needsValues = next.thing && !wirings.has(next.thing);
    const after = async () => {
      if (needsValues) {
        await loadValues().catch(() => {});
      }

      await loadSeries(false).catch(() => {});
      draw();
    };
    draw();
    after();
    say(isNew ? "The tile is added." : "The tile is changed.");
  });
  dlg.el.addEventListener("shown.bs.modal", () => kindSel.focus());
  dlg.el.addEventListener("hidden.bs.modal", () => dlg.el.remove());
  dlg.open();
}

/** A problem with one tile, said above the grid with that tile chosen. */
function tileProblem(t, words, danger) {
  picked = t;
  draw();
  fill(view.note, h("div", { class: `alert ${danger ? "alert-danger" : "alert-warning"} mt-3 mb-0`, role: "alert" }, words));
  focusPick(t);
}

async function saveDraft() {
  if (draft.name.trim() === "") {
    const nameInput = byId("board-name");
    nameInput.classList.add("is-invalid");
    nameInput.focus();
    return;
  }

  // In reading order, so the server's "Tile 3" is the third a person reads.
  const ordered = draft.tiles.slice().sort((a, b) => a.y - b.y || a.x - b.x);
  // A value whose device left the wiring cannot be kept: its tile is chosen, to be changed or taken away.
  const lost = ordered.find((t) => SHOWS_VALUE.includes(t.kind) && !valueOf(t));
  if (lost) {
    tileProblem(lost, "This tile shows a value its controller no longer has: change it, or take it away.", false);
    return;
  }

  try {
    board = await api.put(`/api/dashboards/${id}`, { name: draft.name, columns: draft.columns, tiles: ordered });
    draft = null;
    elsewhere = false;
    picked = null;
    dropEditFromAddress();
    await loadSeries(false).catch(() => {});
    draw();
    say("The dashboard is saved.");
  } catch (e) {
    const which = /^Tile (\d+)/.exec(e.message);
    const t = which ? ordered[Number(which[1]) - 1] : null;
    if (t) {
      tileProblem(t, e.message, true);
    } else {
      fill(view.note, h("div", { class: "alert alert-danger mt-3 mb-0", role: "alert" }, e.message));
    }
  }
}

async function removeBoard() {
  const sure = await ask(`Delete ${board.name}?`, "The dashboard goes for good; its controllers and their values stay as they are.", "Delete it",
    { danger: true });
  if (!sure) {
    return;
  }

  try {
    await api.del(`/api/dashboards/${id}`);
    gone = true;
    location.assign("/");
  } catch (e) {
    fill(view.note, h("div", { class: "alert alert-danger mt-3", role: "alert" }, e.message));
  }
}

// -- full screen ---------------------------------------------------------------------------

async function enterKiosk(full) {
  kiosk = true;
  document.body.classList.add("owl-kiosk");
  view.leave.hidden = false;
  if (full && document.documentElement.requestFullscreen) {
    try {
      await document.documentElement.requestFullscreen();
    } catch {
      // a browser that will not: the page fills its window instead
    }
  }

  await keepAwake();
  say("Full screen. Escape leaves it.");
}

function leaveKiosk() {
  kiosk = false;
  document.body.classList.remove("owl-kiosk");
  view.leave.hidden = true;
  if (document.fullscreenElement) {
    document.exitFullscreen().catch(() => {});
  }

  if (wakeLock) {
    wakeLock.release().catch(() => {});
    wakeLock = null;
  }

  const q = new URLSearchParams(location.search);
  q.delete("kiosk");
  history.replaceState(null, "", `?${q}`);
}

/** A tablet on the wall keeps its screen on while the page is in front (where the browser can). */
async function keepAwake() {
  if (!kiosk || !("wakeLock" in navigator) || document.visibilityState !== "visible") {
    return;
  }

  try {
    wakeLock = await navigator.wakeLock.request("screen");
  } catch {
    wakeLock = null;
  }
}

// -- live ----------------------------------------------------------------------------------------

function later(key, fn, ms) {
  clearTimeout(timers.get(key));
  timers.set(key, setTimeout(fn, ms));
}

function listen() {
  live.on("value", (e) => {
    const c = cards.get(e.thing);
    if (!c) {
      return;
    }

    c.thing.lastSeen = e.at;
    const p = c.properties.find((x) => x.driver === e.driver && x.name === e.name);
    if (!p) {
      later("values", reloadValues, 2000);
      return;
    }

    p.value = e.value;
    p.reportedAt = e.at;
    if (p.desired === e.value) {
      p.desired = null;
      p.desiredAt = null;
    }

    redraw((t) => t.thing === e.thing && t.driver === e.driver && t.name === e.name, true);
  });
  live.on("wish", (e) => {
    const c = cards.get(e.thing);
    const p = c ? c.properties.find((x) => x.driver === e.driver && x.name === e.name) : null;
    if (p && e.value !== p.value) {
      p.desired = e.value;
      p.desiredAt = e.at;
      redraw((t) => t.thing === e.thing && t.driver === e.driver && t.name === e.name);
    } else if (p && waiting(p)) {
      p.desired = null;
      redraw((t) => t.thing === e.thing && t.driver === e.driver && t.name === e.name);
    }
  });
  for (const kind of ["online", "offline"]) {
    live.on(kind, (e) => {
      const c = cards.get(e.thing);
      if (c) {
        c.thing.online = kind === "online";
        redraw((t) => t.thing === e.thing);
      }
    });
  }

  for (const kind of ["wiring_taken", "removed", "key"]) {
    live.on(kind, () => later("values", reloadValues, 1000));
  }

  live.on("dashboard", async (e) => {
    if (e.value !== id || gone) {
      return;
    }

    if (e.name === "removed") {
      away("This dashboard was deleted.");
      return;
    }

    if (draft) {
      // Our own save comes back too; another page's save is said, not taken.
      later("elsewhere", async () => {
        const now = await api.get(`/api/dashboards/${id}`).catch(() => null);
        if (draft && now && now.updated !== board.updated) {
          elsewhere = true;
          drawBar();
        }
      }, 500);
      return;
    }

    later("board", async () => {
      const now = await api.get(`/api/dashboards/${id}`).catch(() => null);
      if (now && !draft && now.updated !== board.updated) {
        board = now;
        await reloadValues();
      }
    }, 300);
  });
  live.onAgain(() => {
    later("values", reloadValues, 100);
  });
  document.addEventListener("fullscreenchange", () => {
    if (!document.fullscreenElement && kiosk && query.get("kiosk") !== "1") {
      leaveKiosk();
    }
  });
  document.addEventListener("visibilitychange", keepAwake);
  // A browser that would not go full screen: Escape still leaves the page's own full screen.
  document.addEventListener("keydown", (e) => {
    if (e.key === "Escape" && kiosk && !document.fullscreenElement && !document.querySelector(".modal.show")) {
      leaveKiosk();
    }
  });
  // The ages and the clock move on; the graphs are read again every five minutes.
  setInterval(() => redraw((t) => t.kind !== "graph"), 15000);
  setInterval(() => redraw((t) => t.kind === "clock"), 1000);
  setInterval(async () => {
    await loadSeries().catch(() => {});
    redraw(() => true);
  }, 5 * 60000);
}

async function reloadValues() {
  if (gone) {
    return;
  }

  try {
    await loadValues();
    await loadSeries();
    draw();
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) {
      away("This dashboard is not here: it may have been deleted.");
    }
  }
}
