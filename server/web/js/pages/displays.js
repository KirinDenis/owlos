// Displays (displays.html): what each display of the person's controllers
// shows (docs/ARCHITECTURE.md 8). One card each: the picture it is sent - the
// server draws it and the controller only shows it - how it stands, and the
// two choices it has: a dashboard or the clock, and the time zone its clock
// and its graphs keep - one of the zones the server knows (on Windows they
// have Windows' names), the browser's own found among them by its offsets.
// A choice is kept as soon as it is made. Its screen is laid out on its own
// glass in the screen editor (screen.html).

import { h, fill, byId, icon } from "../dom.js";
import { api, ApiError } from "../api.js";
import * as fmt from "../format.js";
import * as live from "../live.js";
import { shell, say } from "../shell.js";
import { twin } from "../twin.js";

const main = byId("main");
// A small display is shown at whole pixels, two or three times its size, up to about this wide.
const BIG = 400;
const BROWSER_ZONE = browserZone();
let screens = [];
let zones = [];
let mine = null;
let boards = [];
const cards = new Map();
const timers = new Map();
let first = true;

await shell("displays", "Displays");
zones = await api.get("/api/screens/zones").catch(() => []);
mine = browserMatch(zones);
await load();
// A new picture, a picture shown, a choice made on another page: the card again. A controller online or offline, a
// wiring taken: the list again (a display may be new, or gone).
live.on("screen", (e) => later(`card ${e.thing} ${e.driver}`, () => reloadOne(e.thing, e.driver), 150));
for (const kind of ["online", "offline", "wiring_taken", "removed"]) {
  live.on(kind, () => later("all", load, 300));
}

live.on("dashboard", () => later("all", load, 300));
live.onAgain(() => {
  // the events of the gap are gone: the twins read their state again too
  cards.forEach((c) => c.again());
  later("all", load, 100);
});
// "Since" words grow with the time.
setInterval(() => cards.forEach((c) => c.state()), 30000);
// The twins of the screens their controllers draw: a value of theirs as it comes, and a look each second, as the
// controller looks (the clock turns, a value from another controller grows old).
live.on("value", (e) => cards.forEach((c) => c.value(e)));
setInterval(() => cards.forEach((c) => c.tick()), 1000);

async function load() {
  try {
    [screens, boards] = await Promise.all([api.get("/api/screens"), api.get("/api/dashboards")]);
    draw();
  } catch (e) {
    if (!(e instanceof ApiError) || e.status !== 401) {
      fill(main, h("div", { class: "alert alert-danger" }, e.message));
    }
  }
}

async function reloadOne(thing, device) {
  try {
    const all = await api.get("/api/screens");
    const v = all.find((x) => x.thingId === thing && x.device === device);
    const card = cards.get(key(thing, device));
    if (!v || !card || all.length !== screens.length) {
      screens = all;
      draw();
      return;
    }

    screens = all;
    card.update(v);
  } catch {
    // the next event, or the stream coming back, reads them again
  }
}

function key(thing, device) {
  return `${thing}-${device}`;
}

function draw() {
  // The same displays as before: each card painted where it changed, so a list
  // left open stays open and a "Kept" stays said. New or gone ones: all again.
  const keys = screens.map((v) => key(v.thingId, v.device));
  const before = [...cards.keys()];
  if (keys.length > 0 && keys.length === before.length && keys.every((k, i) => k === before[i])) {
    for (const v of screens) {
      cards.get(key(v.thingId, v.device)).update(v);
    }

    return;
  }

  const focused = document.activeElement && document.activeElement.id;
  cards.clear();
  if (screens.length === 0) {
    fill(main, empty());
    return;
  }

  const list = h("div", { class: "owl-screens" });
  for (const v of screens) {
    const card = screenCard(v);
    cards.set(key(v.thingId, v.device), card);
    list.append(card.el);
  }

  fill(main,
    h("p", { class: "owl-muted owl-lead" },
      "The server draws each picture and sends it to the display's controller; a controller built with its screen draws it itself. " +
      "Choose a dashboard, or the clock."),
    list);
  if (focused && byId(focused)) {
    byId(focused).focus();
  }

  if (first && location.hash.length > 1) {
    // From a controller's page: its display, in view.
    const target = byId(decodeURIComponent(location.hash.slice(1)));
    if (target) {
      target.scrollIntoView({ block: "start" });
      const heading = target.querySelector("h2");
      if (heading) {
        heading.setAttribute("tabindex", "-1");
        heading.focus();
      }
    }
  }

  first = false;
}

function empty() {
  return h("section", { class: "owl-empty owl-card" },
    icon("screen"),
    h("h2", { class: "h4" }, "No displays yet"),
    h("p", { class: "owl-muted" },
      "A display is a device of a controller: add one to a controller's wiring (an OLED, a TFT), and it shows here - the clock at first, then the dashboard you choose for it."),
    h("a", { class: "btn btn-primary", href: "/" }, "To the controllers"));
}

/** A display's card: { el, update(view), state() }. */
function screenCard(v) {
  const id = key(v.thingId, v.device);
  const picture = h("img", { class: "owl-glass-picture", alt: "" });
  const glass = h("div", { class: "owl-glass" }, picture);
  // A screen its controller draws itself is drawn here too, by the controller's own C (js/twin.js), from what the
  // controller has; the server's picture shows until the twin has drawn, and stays when this browser cannot run one.
  const face = { twin: null, canvas: null, starting: false, none: false, drawn: false, read: null, reads: 0 };
  const heading = h("h2", { id: `${id}-name` });
  const about = h("p", { class: "owl-muted owl-small mb-0" });
  const stateLine = h("p", { class: "owl-screen-state owl-small mb-0", id: `${id}-state` });
  const zoneNote = h("div", { class: "alert alert-warning owl-small py-2 px-3 mb-0", role: "status" });
  zoneNote.hidden = true;   // paint() shows it only when there is a note: the first paint with none changes nothing
  const saved =h("p", { class: "owl-muted owl-small mb-0", id: `${id}-saved`, "aria-live": "polite" });

  const showsId = `${id}-shows`;
  const shows = h("select", { class: "form-select", id: showsId, "aria-describedby": `${id}-saved` });
  const zoneId = `${id}-zone`;
  const zone = h("select", { class: "form-select", id: zoneId, "aria-describedby": `${zoneId}-help ${id}-saved` });
  const form = h("form", { class: "owl-screen-form", "aria-labelledby": `${id}-name` },
    h("div", null,
      h("label", { class: "form-label", for: showsId }, "Shows"),
      shows),
    h("div", null,
      h("label", { class: "form-label", for: zoneId }, "Time zone"),
      zone,
      h("div", { class: "form-text", id: `${zoneId}-help` }, "The clock's, and the graphs' times.")),
    saved);
  form.addEventListener("submit", (e) => e.preventDefault());
  // To the screen editor: the screen on this display's own glass, its tiles laid out there.
  const edit = h("a", { class: "btn btn-outline-primary btn-sm", href: `/screen.html?thing=${v.thingId}&device=${encodeURIComponent(v.device)}`,
    "aria-describedby": `${id}-name` });

  const el = h("section", { class: "owl-card owl-screen", id, "aria-labelledby": `${id}-name` },
    glass,
    h("div", { class: "owl-body" },
      h("header", { class: "owl-screen-head" }, heading, about),
      stateLine,
      zoneNote,
      form,
      h("div", null, edit)));

  let view = v;

  // A choice is saved at once. The lists stay as they are while it goes (never
  // disabled, which would take the focus away); a change made meanwhile is
  // saved right after, with the lists as they stand then.
  let saving = false;
  let again = false;
  const choose = async () => {
    if (saving) {
      again = true;
      return;
    }

    saving = true;
    form.setAttribute("aria-busy", "true");
    fill(saved, "Saving...");
    try {
      const dashboardId = shows.value === "" ? null : shows.value;
      view = await api.put(`/api/things/${view.thingId}/screens/${encodeURIComponent(view.device)}`, { dashboardId, timeZone: zone.value });
      const what = dashboardId === null ? "the clock" : (boards.find((b) => b.id === dashboardId) || { name: "the dashboard" }).name;
      fill(saved, `Kept: it shows ${what}, at ${view.timeZone}.`);
      say(`${view.title || view.device} shows ${what}`);
      paint();
    } catch (e) {
      fill(saved, h("span", { class: "text-danger-emphasis" }, e.message));
    } finally {
      saving = false;
      form.removeAttribute("aria-busy");
      if (again) {
        again = false;
        choose();
      }
    }
  };
  shows.addEventListener("change", choose);
  zone.addEventListener("change", choose);

  // One click gives a display that keeps UTC this browser's own time. The note
  // goes with it, so the focus goes to the list that now says the zone.
  const use = h("button", { type: "button", class: "btn btn-sm btn-warning ms-2" }, "Use it");
  use.addEventListener("click", () => {
    if (mine) {
      zone.value = mine.id;
      zone.focus();
      choose();
    }
  });

  // What each part was last painted from. A part is painted again only when it
  // would differ, so a list open, a choice in focus or a button under the
  // pointer never changes under the person as the pictures come and go.
  const painted = { about: "", shows: "", zone: "", note: "", state: "", edit: "" };

  function paint() {
    const name = view.title || view.device;
    if (heading.textContent !== name) {
      fill(heading, name);
    }

    const kind = [view.driverTitle, `${view.width} × ${view.height}`, view.round ? "round" : null, view.mono ? "one colour" : null].filter((x) => x);
    const aboutKey = JSON.stringify([view.thingId, view.thingName, kind]);
    if (painted.about !== aboutKey) {
      painted.about = aboutKey;
      fill(about,
        h("a", { href: `/thing.html?id=${view.thingId}` }, view.thingName),
        ` · ${kind.join(" · ")}`);
    }

    // At whole pixels: a small display two or three times its size, a bigger one as it is (smaller only when the card is).
    const scale = Math.min(3, Math.max(1, Math.floor(BIG / view.width)));
    picture.width = view.width * scale;
    picture.height = view.height * scale;
    picture.classList.toggle("is-pixels", scale >= 2);
    glass.classList.toggle("is-round", view.round);
    picture.alt = `What ${name} shows`;
    twinPaint(name, scale);
    if (!(twinned() && face.drawn)) {
      const src = `/api/things/${view.thingId}/screens/${encodeURIComponent(view.device)}/picture.png?v=${view.picture || "new"}`;
      if (picture.getAttribute("src") !== src) {
        picture.src = src;
      }
    }

    show();

    const showsKey = JSON.stringify(boards.map((b) => [b.id, b.name]));
    if (painted.shows !== showsKey) {
      painted.shows = showsKey;
      fill(shows,
        h("option", { value: "" }, "The clock"),
        boards.map((b) => h("option", { value: b.id }, b.name)));
    }

    const editKey = view.dashboardId ? "board" : "clock";
    if (painted.edit !== editKey) {
      painted.edit = editKey;
      fill(edit, icon("edit"), view.dashboardId ? " Edit the screen" : " Lay a screen out");
    }

    const chosen = view.dashboardId && boards.some((b) => b.id === view.dashboardId) ? view.dashboardId : "";
    if (shows.value !== chosen && document.activeElement !== shows) {
      shows.value = chosen;
    }

    const kept = zones.some((z) => z.id === view.timeZone) ? null : view;
    const zoneKey = JSON.stringify([zones.length, mine ? mine.id : "", kept ? [kept.timeZone, kept.timeZoneKnown] : null]);
    if (painted.zone !== zoneKey) {
      painted.zone = zoneKey;
      fill(zone, zoneChoice(kept));
      zone.value = view.timeZone;
    } else if (zone.value !== view.timeZone && document.activeElement !== zone) {
      zone.value = view.timeZone;
    }

    zone.title = view.timeZone;

    let note = "";
    if (!view.timeZoneKnown) {
      note = `unknown ${view.timeZone}`;
    } else if (view.timeZone === "UTC" && mine && mine.id !== "UTC") {
      note = `utc ${mine.id}`;
    }

    if (painted.note !== note) {
      painted.note = note;
      zoneNote.hidden = note === "";
      if (!view.timeZoneKnown) {
        fill(zoneNote, `This server does not know the time zone ${view.timeZone}: the display keeps UTC until another is chosen.`);
      } else if (note !== "") {
        fill(zoneNote, `Its clock keeps UTC; this browser keeps ${mine.id}.`, use);
      }
    }

    state();
  }

  function state() {
    const [mark, words] = stateWords(view);
    const key = `${mark.className} ${words}`;
    if (painted.state !== key) {
      painted.state = key;
      fill(stateLine, mark, h("span", {}, words));
    }
  }

  function twinned() {
    return view.drawnBy === "controller" && !face.none;
  }

  // The twin started once; its state read again when what it draws from changes (view.twin: the wiring, the screen
  // chosen, what the server sends the controller for it) - the controller's own values come with the live events.
  // Another screen, drawn by the server: its picture again.
  function twinPaint(name, scale) {
    if (!twinned()) {
      if (face.drawn) {
        face.drawn = false;
        face.read = null;
        face.twin.again();
      }

      return;
    }

    if (!face.twin) {
      if (!face.starting) {
        startTwin();
      }

      return;
    }

    face.canvas.style.width = `${view.width * scale}px`;
    face.canvas.classList.toggle("is-pixels", scale >= 2);
    face.canvas.setAttribute("aria-label", `What ${name} shows`);
    if (face.read !== view.twin) {
      readTwin();
    }
  }

  async function startTwin() {
    face.starting = true;
    const t = await twin();
    face.starting = false;
    if (!t) {
      face.none = true;
      return;
    }

    face.twin = t;
    face.canvas = h("canvas", { class: "owl-glass-picture", role: "img" });
    paint();
  }

  async function readTwin() {
    face.read = view.twin;
    const n = ++face.reads;
    try {
      const got = await api.get(`/api/things/${view.thingId}/screens/${encodeURIComponent(view.device)}/twin`);
      if (n === face.reads && twinned()) {
        face.twin.take(got);
        tick();
      }
    } catch {
      if (n === face.reads) {
        face.read = null;           // read again with the card's next view
      }
    }
  }

  // The canvas in the glass once the twin has drawn on it, else the server's picture.
  function show() {
    const want = twinned() && face.drawn ? face.canvas : picture;
    if (glass.firstChild !== want) {
      glass.replaceChildren(want);
    }
  }

  function tick() {
    if (!twinned() || !face.twin) {
      return;
    }

    face.twin.online = view.online;
    if (face.twin.paint(face.canvas) && !face.drawn) {
      face.drawn = true;
      show();
    }
  }

  function value(e) {
    if (e.thing === view.thingId && twinned() && face.twin) {
      face.twin.value(e.driver, e.name, e.value, Date.parse(e.at));
    }
  }

  paint();
  return {
    el,
    update(next) {
      view = next;
      paint();
    },
    state,
    tick,
    value,
    again() {
      face.read = null;
    },
  };
}

/** How a display stands, as a dot and words: the shape of the dot says it too. */
function stateWords(v) {
  const size = v.bytes ? ` A picture of ${fmt.bytes(v.bytes)}.` : "";
  const since = v.shownSince ? ` since ${fmt.moment(new Date(v.shownSince))}` : "";
  // A controller built with this screen draws it itself: the server sends it only the screen's settings.
  const itself = v.drawnBy === "controller";
  const older = v.rebuild ? " Its firmware holds an older layout of this screen: the server draws it until the controller is built again." : "";
  switch (v.state) {
    case "shown":
      return itself
        ? [dot("is-online"), `Its controller draws this screen itself${since}, as its firmware was built.`]
        : [dot("is-online"), `Shows this picture${since}.${size}${older}`];
    case "sending":
      return itself
        ? [dot("is-sending"), "Sending the screen's new settings to the controller, which draws it itself."]
        : [dot("is-sending"), `Sending the new picture to the controller.${size}${older}`];
    case "offline":
      return [dot("is-offline"), "The controller is offline: the display keeps the last picture it got."];
    case "wiring":
      return [dot("is-never"), "Shown once the controller runs its new wiring."];
    case "no_key":
      return [dot("is-never"), "The controller has not been set up yet: its pictures go once it is online."];
    case "too_big":
      return [dot("is-fault"), "The display's controller could not take this picture: it is too big for it. A dashboard of fewer tiles packs smaller."];
    case "unusable":
      return [dot("is-fault"), "The display's controller could not show this picture."];
    default:
      return [dot("is-never"), v.state];
  }
}

function dot(kind) {
  return h("span", { class: `owl-dot ${kind}`, "aria-hidden": "true" });
}

function browserZone() {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";
  } catch {
    return "UTC";
  }
}

/**
 * The browser's own time among the server's zones: its zone by its name (a
 * Linux server has the same names), else the first with its offsets in
 * January and July - the one naming its city when there are several
 * ("Tokyo Standard Time" for Asia/Tokyo among Windows' zones).
 */
function browserMatch(list) {
  const same = list.find((z) => z.id === BROWSER_ZONE);
  if (same) {
    return same;
  }

  const year = new Date().getFullYear();
  const january = -new Date(Date.UTC(year, 0, 15, 12)).getTimezoneOffset();
  const july = -new Date(Date.UTC(year, 6, 15, 12)).getTimezoneOffset();
  const alike = list.filter((z) => z.january === january && z.july === july);
  const city = (BROWSER_ZONE.split("/").pop() || "").replace(/_/g, " ");
  return alike.find((z) => city.length > 0 && z.id.includes(city)) || alike[0] || null;
}

/**
 * The time zone choice: this browser's time first, then UTC, then every zone
 * the server knows in groups by their standard offset ("UTC+01:00"); a zone
 * the display keeps that the list lacks at the very top.
 */
function zoneChoice(kept) {
  const items = [];
  if (kept) {
    items.push(h("option", { value: kept.timeZone }, kept.timeZoneKnown ? kept.timeZone : `${kept.timeZone} (not known to this server)`));
  }

  const own = mine && mine.id !== "UTC" ? mine : null;
  if (own) {
    items.push(h("optgroup", { label: "This browser's time" }, h("option", { value: own.id }, own.id)));
  }

  let group = null;
  for (const z of zones) {
    if (z === own) {
      continue;
    }

    if (z.id === "UTC") {
      items.push(h("option", { value: z.id }, "UTC"));
      continue;
    }

    const label = offsetWords(z.offset);
    if (!group || group.label !== label) {
      group = h("optgroup", { label });
      items.push(group);
    }

    group.append(h("option", { value: z.id }, z.id));
  }

  return items;
}

/** A standard offset in minutes as people write it: "UTC+01:00", "UTC-03:30". */
function offsetWords(minutes) {
  const sign = minutes < 0 ? "-" : "+";
  const m = Math.abs(minutes);
  return `UTC${sign}${String(Math.floor(m / 60)).padStart(2, "0")}:${String(m % 60).padStart(2, "0")}`;
}

/** One call of a kind at a time, a little later: a burst of events draws once. */
function later(name, fn, ms) {
  clearTimeout(timers.get(name));
  timers.set(name, setTimeout(fn, ms));
}
