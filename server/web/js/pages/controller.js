// A controller (thing.html?id=...): first its state and since when, and what
// needs the person; then its values now with their day under each, its
// wiring; beside them its week online, its health, the firmware this server
// builds for it, its settings (docs/ARCHITECTURE.md 7, 11.4). Values, states
// and builds change live.

import { h, fill, byId, icon, busyButton } from "../dom.js";
import { api, ApiError } from "../api.js";
import * as fmt from "../format.js";
import * as live from "../live.js";
import { strip } from "../charts.js";
import { valueTile, waiting } from "../tiles.js";
import { shell, title, say } from "../shell.js";
import { catalog } from "../catalog.js";
import { stateOf, badge, since, bars, deviceProblem } from "../state.js";
import { mountWiring } from "../wiring.js";
import { mountBuilds } from "../builds.js";
import { ask, showLine } from "../dialog.js";
import { usbWorks, USB_NEEDS } from "../usb/can.js";

const DAY_HOURS = 24;
const WEEK_DAYS = 7;
const POINTS = 96;
const LINKS_SHOWN = 6;
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

const id = new URLSearchParams(location.search).get("id") || "";
const main = byId("main");
let cat = null;
let card = null;
let wiring = null;
let conn = null;
let series = new Map();
let week = [];
let names = new Map();
let dayFrom = new Date();
let dayTo = new Date();
let weekFrom = new Date();
let weekTo = new Date();
let shownKeys = "";
let allLinks = false;
let gone = false;
let settingsBuilt = false;
let nameInput = null;
const tiles = new Map();
const heads = new Map();
const view = {};
let wiringCard = null;
let buildsCard = null;
const timers = new Map();

const CARD = { load: loadCard, draw: () => { drawHead(); refreshValues(); wiringCard.show(wiring, card.thing); drawHealth(); buildsCard.show(card.thing); drawSettings(); } };
const WIRING = { load: loadWiring, draw: () => { wiringCard.show(wiring, card.thing); drawValues(); } };
const CONNECTION = { load: loadConnection, draw: () => { drawHead(); drawConnection(); drawHealth(); } };
const SERIES = { load: loadSeries, draw: () => refreshValues() };

await shell("controllers", "Controller");
if (GUID.test(id)) {
  await start();
} else {
  away("No controller is chosen.");
}

async function start() {
  cat = await catalog();
  try {
    await Promise.all([loadCard(), loadWiring(), loadConnection(), loadSeries()]);
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) {
      away("This controller is not here: it may have been deleted.");
    } else if (!(e instanceof ApiError) || e.status !== 401) {
      fill(main, h("div", { class: "alert alert-danger" }, e.message));
    }

    return;
  }

  build();
  drawHead();
  drawValues();
  wiringCard.show(wiring, card.thing);
  drawConnection();
  drawHealth();
  buildsCard.show(card.thing);
  drawSettings();
  listen();
}

// -- reading ---------------------------------------------------------------------------

async function loadCard() {
  card = await api.get(`/api/things/${id}`);
}

async function loadWiring() {
  wiring = await api.get(`/api/things/${id}/wiring`);
}

async function loadConnection() {
  const [c, strips, list] = await Promise.all([
    api.get(`/api/things/${id}/links?days=${WEEK_DAYS}`),
    api.get(`/api/things/strips?hours=${WEEK_DAYS * 24}`),
    api.get("/api/things"),
  ]);
  conn = c;
  weekTo = new Date();
  weekFrom = new Date(weekTo.getTime() - WEEK_DAYS * 86400000);
  const mine = strips.find((x) => x.thing === id);
  week = mine ? mine.spans : [];
  names = new Map(list.map((t) => [t.id, t.name]));
}

async function loadSeries() {
  const list = await api.get(`/api/things/${id}/series?hours=${DAY_HOURS}&points=${POINTS}`);
  dayTo = new Date();
  dayFrom = new Date(dayTo.getTime() - DAY_HOURS * 3600000);
  series = new Map(list.map((x) => [`${x.driver}.${x.name}`, x]));
}

/** Read again what changed, then draw it; a 404 means it was deleted meanwhile. */
async function again(...steps) {
  if (gone) {
    return;
  }

  try {
    await Promise.all(steps.map((s) => s.load()));
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) {
      away("This controller was deleted.");
    }

    return;
  }

  for (const s of steps) {
    s.draw();
  }
}

// -- the page's parts ----------------------------------------------------------------------

function section(titleText, note) {
  const body = h("div", { class: "owl-body" });
  const el = h("section", { class: "owl-card" },
    h("header", null, h("h3", null, titleText), note ? h("span", { class: "owl-small owl-muted" }, note) : null),
    body);
  return { el, body };
}

function build() {
  view.crumb = h("li", { class: "breadcrumb-item active", "aria-current": "page" });
  view.head = h("section", { class: "owl-head", "aria-label": "Its state" });
  view.problems = h("div");
  view.connect = h("div");
  view.values = section("Values", `now, and the last ${DAY_HOURS} hours`);
  view.wiring = h("section", { class: "owl-card", "aria-label": "Wiring" });
  view.connection = section("Connection", `the last ${WEEK_DAYS} days`);
  view.health = section("Health");
  view.firmware = section("Firmware", "built by this server");
  view.settings = section("Settings");
  wiringCard = mountWiring(view.wiring, {
    thingId: id,
    cat,
    onSaved: (w) => {
      wiring = w;
      wiringCard.show(wiring, card.thing);
      drawValues();
    },
  });
  buildsCard = mountBuilds(view.firmware.body, { thingId: id, cat });
  fill(main,
    h("nav", { "aria-label": "Where you are" },
      h("ol", { class: "breadcrumb owl-small mb-2" },
        h("li", { class: "breadcrumb-item" }, h("a", { href: "/" }, "Controllers")),
        view.crumb)),
    view.head,
    view.problems,
    h("div", { class: "owl-phi" },
      h("div", { class: "owl-stack" }, view.connect, view.values.el, view.wiring),
      h("div", { class: "owl-stack" }, view.connection.el, view.health.el, view.firmware.el, view.settings.el)));
}

function away(text) {
  gone = true;
  fill(main, h("section", { class: "owl-empty owl-card" },
    h("h2", { class: "h4" }, text),
    h("p", { class: "mb-0" }, h("a", { class: "btn btn-primary", href: "/" }, "To the controllers"))));
}

/** The open link, if it is online: since when, through which network. */
function openLink() {
  return conn && conn.links.length > 0 && !conn.links[0].ended ? conn.links[0] : null;
}

// -- the head: its state first ---------------------------------------------------------------

function drawHead() {
  const t = card.thing;
  title(t.name);
  view.crumb.textContent = t.name;
  const st = stateOf(t);
  const open = openLink();
  const facts = [cat.chipTitle(t.chip), t.board, t.firmware ? `firmware ${t.firmware}` : null].filter((x) => x).join(" · ");
  fill(view.head,
    h("h2", { class: "owl-head-state" }, badge(st)),
    h("span", { class: "owl-muted" }, st.key === "fault" && open ? `online for ${fmt.span((Date.now() - new Date(open.began)) / 1000)}` : since(t, open && open.began)),
    facts ? h("span", { class: "owl-muted" }, facts) : null,
    t.online && t.rssi ? h("span", { class: "owl-small" }, bars(t.rssi), ` ${fmt.signal(t.rssi).word}, ${t.rssi} dBm`) : null,
    open && open.gatewayId ? h("span", { class: "owl-small owl-muted" }, "through ",
      h("a", { href: `/thing.html?id=${open.gatewayId}` }, names.get(open.gatewayId) || "another controller")) : null);
  fill(view.problems, t.problems.length === 0 ? null : h("div", { class: "alert alert-danger owl-problems", role: "status" },
    h("strong", null, "Needs you"),
    h("ul", { class: "mb-0 mt-1" }, t.problems.map((p) => h("li", null, p)))));
  // made once, not at every redraw: a button made anew under a keyboard's focus would lose it
  if (t.lastSeen) {
    fill(view.connect);
  } else if (!view.connect.firstChild) {
    fill(view.connect, connectCard());
  }
}

function connectCard() {
  const c = section("Connect it");
  c.el.classList.add("border-warning");
  const steps = h("ol", { class: "mb-0" },
    h("li", null, "Put the OWLOS firmware on it."),
    h("li", null, "Give it your WiFi and its setup line - the line shown when it was added - over its USB console. Lost the line? Make a new key under Settings."),
    h("li", null, "Once it is on the network it shows here as online, and takes its wiring."));
  if (!usbWorks()) {
    fill(c.body, steps, h("p", { class: "owl-small owl-muted mt-2 mb-0" }, USB_NEEDS));
    return c.el;
  }

  // Never seen: a new key costs nothing, and the panel does all three steps over the cable
  const usb = h("button", { type: "button", class: "btn btn-primary", "aria-describedby": "usb-help" }, icon("usb"), " Set it up over USB");
  // busy, not disabled, while the key is made: a disabled button drops the focus, and the dialog gives it back here
  let asking = false;
  usb.addEventListener("click", async () => {
    if (asking) {
      return;
    }
    asking = true;
    busyButton(usb, true);
    try {
      const { setUpOverUsb } = await import("../usb/setup.js");
      const r = await api.post(`/api/things/${id}/token`);
      card.thing = r.thing;
      setUpOverUsb({ thing: r.thing, line: r.setupLine, chips: cat.chips, onPage: true, signer: r.signer });
    } catch (err) {
      say(err.message);
    } finally {
      asking = false;
      busyButton(usb, false);
    }
  });
  fill(c.body,
    h("p", null, "Plugged into this computer, the panel does it all over the cable: the firmware, the WiFi and its setup line."),
    h("p", { class: "mb-1" }, usb),
    h("p", { class: "owl-small owl-muted", id: "usb-help" }, "It gets a new key on the way: a setup line given out before stops working."),
    h("details", null, h("summary", { class: "owl-small" }, "By hand"), steps));
  return c.el;
}

// -- values: a device each, a tile each --------------------------------------------------------

function drawValues() {
  tiles.clear();
  heads.clear();
  const groups = new Map();
  for (const p of card.properties) {
    if (p.driver === "sys") {
      continue;
    }

    if (!groups.has(p.driver)) {
      groups.set(p.driver, []);
    }

    groups.get(p.driver).push(p);
  }

  shownKeys = keysOf(card.properties);
  const order = wiring.devices.map((d) => d.id);
  for (const k of groups.keys()) {
    if (!order.includes(k)) {
      order.push(k);
    }
  }

  if (order.length === 0) {
    fill(view.values.body, h("p", { class: "owl-muted mb-0" }, "Nothing is wired yet: add its devices under Wiring, and their values come here."));
    return;
  }

  fill(view.values.body, order.map((devId) => deviceBlock(devId, wiring.devices.find((d) => d.id === devId) || null, groups.get(devId) || [])));
}

function keysOf(properties) {
  return properties.filter((p) => p.driver !== "sys").map((p) => `${p.driver}.${p.name}`).sort().join(" ");
}

/** The same values as drawn: each tile draws itself again; other values: the whole card again. */
function refreshValues() {
  if (keysOf(card.properties) !== shownKeys) {
    drawValues();
    return;
  }

  for (const p of card.properties) {
    const t = tiles.get(`${p.driver}.${p.name}`);
    if (t) {
      t.p = p;
      t.draw(false);
    }
  }

  for (const f of heads.values()) {
    f();
  }
}

function deviceBlock(devId, dev, props) {
  const drv = dev ? cat.driver(dev.driver) : null;
  const order = (name) => (drv ? drv.values.findIndex((v) => v.name === name) : 0);
  const values = props.filter((p) => p.name !== "state").sort((a, b) => order(a.name) - order(b.name));
  const head = h("div", { class: "owl-device-head" });
  const drawDeviceHead = () => {
    const state = card.properties.find((p) => p.driver === devId && p.name === "state");
    const problem = state ? deviceProblem(state.value) : null;
    const about = [dev ? cat.short(dev.driver) : "no longer in the wiring", dev && dev.title ? devId : null, dev && dev.place === "partner" ? "on the partner" : null];
    fill(head,
      h("h4", { class: "h6 m-0" }, dev && dev.title ? dev.title : devId),
      h("span", { class: "owl-muted owl-small" }, about.filter((x) => x).join(" · ")),
      problem ? h("span", { class: "owl-state owl-small text-danger-emphasis" }, h("span", { class: "owl-dot is-fault", "aria-hidden": "true" }), problem) : null,
      state && state.value === "starting" ? h("span", { class: "owl-small owl-muted" }, "starting") : null,
      state && state.value === "warming_up" ? h("span", { class: "owl-small owl-muted" }, "warming up: its numbers still settle") : null,
      drv && drv.kind === "display"
        ? h("a", { class: "owl-small ms-auto", href: `/displays.html#${encodeURIComponent(`${id}-${devId}`)}` }, "What it shows")
        : null);
  };
  heads.set(devId, drawDeviceHead);
  drawDeviceHead();
  const has = props.some((p) => p.name === "state");
  return h("section", { class: "owl-device", "aria-label": dev && dev.title ? dev.title : devId },
    head,
    values.length > 0
      ? h("div", { class: "owl-tiles" }, values.map((p) => tile(p, drv)))
      : h("p", { class: "owl-muted owl-small mb-0" }, emptyWords(drv, has, card.properties.find((p) => p.driver === devId && p.name === "state"))));
}

/** Why a device shows no values: it has none, it does not answer, or the controller has not run its wiring yet. */
function emptyWords(drv, hasState, state) {
  if (drv && drv.values.length === 0) {
    return "It has no values of its own.";
  }

  if (state && deviceProblem(state.value)) {
    return "Its values come once it answers.";
  }

  return hasState ? "Its values come once it starts." : "No values yet: they come once the controller runs this wiring.";
}

function tile(p, drv) {
  const meta = drv ? drv.values.find((v) => v.name === p.name) : null;
  const key = `${p.driver}.${p.name}`;
  const t = valueTile(p, meta, {
    thingId: id,
    control: true,
    online: () => card.thing.online,
    series: () => series.get(key) || null,
    from: () => dayFrom,
    to: () => dayTo,
  });
  tiles.set(t.key, t);
  t.draw(false);
  return t.box;
}

// -- connection: the week, the drops and restarts, the links ---------------------------------------

/** once, twice, 3 times */
function times(n) {
  return n === 1 ? "once" : n === 2 ? "twice" : `${n} times`;
}

function percent(share) {
  const v = share * 100;
  return v > 99 && v < 100 ? v.toLocaleString(fmt.LOCALE, { maximumFractionDigits: 1 }) : String(Math.round(v));
}

function drawConnection() {
  // "its power came on", or "its power came on (2 times), a crash (panic)"
  const by = Object.entries(conn.restartsBy).sort((a, b) => b[1] - a[1]).map(([r, n]) => (n > 1 ? `${fmt.reset(r)} (${times(n)})` : fmt.reset(r)));
  const faultWords = conn.faults === conn.restarts
    ? (conn.restarts === 1 ? "a fault: nobody chose it" : "all of them faults: nobody chose them")
    : (conn.faults === 1 ? "one of them a fault" : `${conn.faults} of them faults`);
  const facts = h("dl", { class: "owl-facts mt-3" },
    h("dt", null, "Online"),
    h("dd", null, conn.lastSeen ? `${percent(conn.onlineShare)} % of the time` : "never yet"),
    h("dt", null, "Drops"),
    h("dd", null, conn.drops === 0 ? "none" : [times(conn.drops), h("span", { class: "owl-muted" }, ": it went silent or lost the server")]),
    h("dt", null, "Restarts"),
    h("dd", null, conn.restarts === 0 ? "none" : [h("div", null, `${times(conn.restarts)}: ${by.join(", ")}`),
      conn.faults > 0 ? h("div", null, h("span", { class: "owl-state text-danger-emphasis" },
        h("span", { class: "owl-dot is-fault", "aria-hidden": "true" }), faultWords)) : null]));
  const links = allLinks ? conn.links : conn.links.slice(0, LINKS_SHOWN);
  const rows = links.map((l) => {
    const end = l.ended ? new Date(l.ended) : new Date();
    return h("tr", null,
      h("td", null, fmt.moment(l.began), l.restarted ? h("div", { class: l.fault ? "text-danger-emphasis" : "owl-muted" }, `after a restart: ${fmt.reset(l.reset)}`) : null),
      h("td", { class: "owl-num text-nowrap" }, fmt.span((end - new Date(l.began)) / 1000)),
      h("td", null, l.ended ? fmt.ended(l.endReason) : h("span", { class: "owl-state" }, h("span", { class: "owl-dot is-online", "aria-hidden": "true" }), "online now")),
      h("td", null, l.gatewayId ? `through ${names.get(l.gatewayId) || "a controller"}` : [l.ssid, l.channel ? `ch ${l.channel}` : null].filter((x) => x).join(", "),
        l.rssi ? h("div", { class: "owl-muted owl-num" }, `${l.rssi} dBm`) : null));
  });
  const more = conn.links.length > LINKS_SHOWN
    ? h("button", { type: "button", class: "btn btn-sm btn-link px-0", "aria-expanded": String(allLinks) }, allLinks ? "Show fewer" : `Show all ${conn.links.length}`)
    : null;
  if (more) {
    more.addEventListener("click", () => {
      allLinks = !allLinks;
      drawConnection();
    });
  }

  fill(view.connection.body,
    h("div", { class: "owl-legend owl-small mb-1" },
      h("span", null, h("span", { class: "owl-key is-on" }), "online"),
      h("span", null, h("span", { class: "owl-key is-restart" }), "restart"),
      h("span", null, h("span", { class: "owl-key is-fault" }), "fault")),
    strip(week, weekFrom, weekTo, { days: true }),
    facts,
    conn.links.length === 0 ? null : h("div", { class: "table-responsive mt-3" },
      h("table", { class: "table owl-links caption-top mb-0" },
        h("caption", { class: "owl-small" }, "Its links, the newest first"),
        h("thead", null, h("tr", null,
          h("th", { scope: "col" }, "Began"),
          h("th", { scope: "col" }, "For"),
          h("th", { scope: "col" }, "Ended"),
          h("th", { scope: "col" }, "Network"))),
        h("tbody", null, rows))),
    more);
}

// -- health: what the controller says of itself (its "sys" values) ------------------------------------

function drawHealth() {
  const t = card.thing;
  const sys = (n) => card.properties.find((p) => p.driver === "sys" && p.name === n);
  const rows = [];
  const add = (term, ...dd) => rows.push(h("dt", null, term), h("dd", null, dd));
  const rssi = sys("rssi");
  if (rssi) {
    add("WiFi signal", bars(Number(rssi.value)), ` ${fmt.signal(Number(rssi.value)).word}, ${rssi.value} dBm`);
  }

  const up = sys("uptime");
  if (up) {
    add("Running for", fmt.span(Number(up.value)), t.online ? null : h("span", { class: "owl-muted" }, ", when last heard"));
  }

  const heap = sys("heap");
  const least = sys("heap_min");
  if (heap) {
    add("Free memory", fmt.bytes(heap.value), least ? h("span", { class: "owl-muted" }, `, the least ${fmt.bytes(least.value)}`) : null);
  }

  const temp = sys("temp");
  if (temp) {
    add("Chip temperature", `${fmt.number(temp.value, "C")} ${fmt.unit("C")}`);
  }

  const l = conn.links[0];
  if (l && l.ssid && !l.gatewayId) {
    add("Network", `${l.ssid}, channel ${l.channel}`);
  }

  if (l && l.ip) {
    add("Address", l.ip);
  }

  if (t.lastReset) {
    add("Last restart", fmt.reset(t.lastReset));
  }

  if (t.lastSeen) {
    add("Last heard", h("span", { title: fmt.full(t.lastSeen) }, fmt.ago(t.lastSeen)));
  }

  fill(view.health.body, rows.length > 0
    ? h("dl", { class: "owl-facts" }, rows)
    : h("p", { class: "owl-muted mb-0" }, "It says how it is once it is online: its signal, its memory, how long it runs."));
}

// -- settings: its name, its key, deleting it -----------------------------------------------------------

function drawSettings() {
  const t = card.thing;
  if (settingsBuilt) {
    if (document.activeElement !== nameInput) {
      nameInput.value = t.name;
    }

    return;
  }

  settingsBuilt = true;
  nameInput = h("input", { class: "form-control", id: "set-name", value: t.name, maxlength: 40, required: true, autocomplete: "off",
    "aria-describedby": "set-name-error" });
  const nameError = h("div", { class: "invalid-feedback", id: "set-name-error" });
  const nameDone = h("div", { class: "form-text", role: "status" });
  const rename = h("form", { novalidate: true, class: "mb-4" },
    h("label", { class: "form-label", for: "set-name" }, "Name"),
    h("div", { class: "input-group has-validation" }, nameInput, h("button", { class: "btn btn-outline-primary", type: "submit" }, "Rename"), nameError),
    nameDone);
  rename.addEventListener("submit", async (e) => {
    e.preventDefault();
    nameInput.classList.remove("is-invalid");
    fill(nameDone);
    try {
      card.thing = await api.patch(`/api/things/${id}`, { name: nameInput.value.trim() });
      drawHead();
      fill(nameDone, `It is called ${card.thing.name} now.`);
    } catch (err) {
      nameInput.classList.add("is-invalid");
      nameError.textContent = err.message;
      nameInput.focus();
    }
  });

  const rekey = h("button", { type: "button", class: "btn btn-outline-secondary" }, "Make a new key");
  rekey.addEventListener("click", async () => {
    const sure = await ask("Make a new key?",
      "The old key stops working at once: the controller goes offline and stays so until it gets the new setup line.", "Make a new key", { danger: true });
    if (!sure) {
      return;
    }

    try {
      const r = await api.post(`/api/things/${id}/token`);
      card.thing = r.thing;
      drawHead();
      showLine("The new setup line", "Give it to the controller: this is the only time it is shown.", r.setupLine,
        usbWorks() ? { usb: async () => (await import("../usb/setup.js")).setUpOverUsb({ thing: r.thing, line: r.setupLine, chips: cat.chips, onPage: true, signer: r.signer }) } : {});
    } catch (err) {
      say(err.message);
    }
  });

  const typed = h("input", { class: "form-control", id: "set-delete", autocomplete: "off", "aria-describedby": "set-delete-help" });
  const del = h("button", { type: "submit", class: "btn btn-danger", disabled: true }, "Delete it");
  typed.addEventListener("input", () => {
    del.disabled = typed.value.trim() !== card.thing.name;
  });
  const remove = h("form", { novalidate: true },
    h("label", { class: "form-label", for: "set-delete" }, "To delete it, type its name"),
    h("div", { class: "input-group" }, typed, del),
    h("div", { class: "form-text", id: "set-delete-help" }, "Its wiring and all its history go, for good; its key stops working."));
  remove.addEventListener("submit", async (e) => {
    e.preventDefault();
    if (typed.value.trim() !== card.thing.name) {
      return;
    }

    del.disabled = true;
    try {
      await api.del(`/api/things/${id}`);
      gone = true;
      location.assign("/");
    } catch (err) {
      say(err.message);
      del.disabled = false;
    }
  });

  fill(view.settings.body,
    rename,
    h("h4", { class: "h6" }, "Its key"),
    h("p", { class: "owl-muted owl-small" }, "The setup line holds the controller's key. A new key is for a lost line, or a controller that changed hands."),
    h("p", { class: "mb-4" }, rekey),
    h("h4", { class: "h6" }, "Delete it"),
    remove);
}

// -- live ---------------------------------------------------------------------------------------------

function listen() {
  live.on("value", (e) => {
    if (e.thing !== id || gone) {
      return;
    }

    const p = card.properties.find((x) => x.driver === e.driver && x.name === e.name);
    if (!p) {
      later("card", () => again(CARD), 300);
      return;
    }

    p.value = e.value;
    p.reportedAt = e.at;
    card.thing.lastSeen = e.at;
    if (waiting(p) === false) {
      p.desired = null;
      p.desiredAt = null;
    }

    if (e.driver === "sys") {
      if (e.name === "rssi") {
        card.thing.rssi = Number(e.value) || null;
        later("head", drawHead, 200);
      }

      later("health", drawHealth, 200);
      return;
    }

    if (e.name === "state") {
      const f = heads.get(e.driver);
      if (f) {
        f();
      }

      later("card", () => again(CARD), 300);
      return;
    }

    const t = tiles.get(`${e.driver}.${e.name}`);
    if (t) {
      t.draw(true);
    }
  });
  live.on("wish", (e) => {
    if (e.thing !== id) {
      return;
    }

    const p = card.properties.find((x) => x.driver === e.driver && x.name === e.name);
    // A wish the controller has already carried out (its value came first) waits for nothing.
    if (p && e.value !== p.value) {
      p.desired = e.value;
      p.desiredAt = e.at;
      const t = tiles.get(`${e.driver}.${e.name}`);
      if (t) {
        t.draw(false);
      }
    }
  });
  for (const kind of ["online", "offline"]) {
    live.on(kind, (e) => {
      if (e.thing === id) {
        say(`${card.thing.name} is ${kind}`);
        later("state", () => again(CARD, CONNECTION), 300);
      }
    });
  }

  for (const kind of ["wiring", "wiring_taken"]) {
    live.on(kind, (e) => {
      if (e.thing === id) {
        later("wiring", () => again(CARD, WIRING), 300);
      }
    });
  }

  live.on("key", (e) => {
    if (e.thing === id) {
      later("state", () => again(CARD, CONNECTION), 300);
    }
  });
  live.on("removed", (e) => {
    if (e.thing === id) {
      away("This controller was deleted.");
    }
  });
  live.on("build", (e) => {
    if (e.thing === id && !gone) {
      later("builds", () => buildsCard.heard(), 200);
    }
  });
  live.on("update", (e) => {
    if (e.thing === id && !gone) {
      buildsCard.heardUpdate(e);
    }
  });
  live.onAgain(() => {
    later("all", () => again(CARD, WIRING, CONNECTION, SERIES), 100);
    buildsCard.again();
  });
  // The ages and the "for" words grow; the day's graphs and the week's strip are read again now and then.
  setInterval(() => {
    if (!gone) {
      drawHead();
      for (const t of tiles.values()) {
        t.draw(false);
      }
    }
  }, 15000);
  setInterval(() => later("slow", () => again(SERIES, CONNECTION), 0), 5 * 60000);
}

/** One call of a kind at a time, a little later: a burst of events draws once. */
function later(key, fn, ms) {
  clearTimeout(timers.get(key));
  timers.set(key, setTimeout(fn, ms));
}
