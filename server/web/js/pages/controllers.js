// Controllers (index.html): the first screen answers "is everything working?"
// - the state before the detail (docs/ARCHITECTURE.md 7). Above, how many are
// online and who needs what; below, one row each: its state and since when,
// its name, its numbers now, its last 24 hours as a strip, its signal.

import { h, fill, byId, icon, owl } from "../dom.js";
import { api, ApiError } from "../api.js";
import * as fmt from "../format.js";
import * as live from "../live.js";
import { strip } from "../charts.js";
import { shell, say, bootstrap } from "../shell.js";
import { catalog } from "../catalog.js";
import { stateOf, badge, since, bars, headline } from "../state.js";
import { usbWorks, USB_NEEDS } from "../usb/can.js";

const HOURS = 24;
const main = byId("main");
let cards = [];
let spans = new Map();
let stripsFrom = new Date();
let stripsTo = new Date();
const rows = new Map();
let heroKey = "";
let heroBox = null;
let tbody = null;

await shell("controllers", "Controllers");
const cat = await catalog();
await load();
live.on("value", onValue);
for (const kind of ["online", "offline", "wiring_taken", "removed", "key"]) {
  live.on(kind, (e) => {
    if (kind === "online" || kind === "offline") {
      const c = cards.find((x) => x.thing.id === e.thing);
      if (c) {
        say(`${c.thing.name} is ${kind}`);
      }
    }

    later(load, 300);
  });
}

live.onAgain(() => later(load, 100));
// The strips grow with the time, the "for" and "since" words too.
setInterval(() => later(load, 0), 60000);
setInterval(() => cards.forEach(updateRow), 15000);

async function load() {
  try {
    const [c, st] = await Promise.all([api.get("/api/things/cards"), api.get(`/api/things/strips?hours=${HOURS}`)]);
    cards = c;
    stripsTo = new Date();
    stripsFrom = new Date(stripsTo.getTime() - HOURS * 3600000);
    spans = new Map(st.map((x) => [x.thing, x.spans]));
    draw();
  } catch (e) {
    if (!(e instanceof ApiError) || e.status !== 401) {
      fill(main, h("div", { class: "alert alert-danger" }, e.message));
    }
  }
}

function draw() {
  if (cards.length === 0) {
    rows.clear();
    tbody = null;
    heroBox = null;
    fill(main, empty());
    return;
  }

  if (!tbody) {
    heroBox = h("section", { class: "owl-hero", "aria-label": "Is everything working?" });
    tbody = h("tbody", { role: "rowgroup" });
    fill(main,
      heroBox,
      h("div", { class: "d-flex flex-wrap align-items-end gap-3 mb-2" },
        h("h2", { class: "h5 m-0" }, "All controllers"),
        h("span", { class: "owl-legend owl-small me-auto" },
          h("span", { class: "owl-muted" }, `the last ${HOURS} hours:`),
          h("span", null, h("span", { class: "owl-key is-on" }), "online"),
          h("span", null, h("span", { class: "owl-key is-restart" }), "restart"),
          h("span", null, h("span", { class: "owl-key is-fault" }), "fault")),
        h("button", { type: "button", class: "btn btn-primary", onclick: openAdd }, icon("plus"), " Add a controller")),
      // The roles are said, so a phone's stacked rows (owlos.css) stay a table to a screen reader.
      h("div", { class: "table-responsive" },
        h("table", { class: "table table-hover owl-list align-middle", role: "table", "aria-label": "All controllers" },
          h("thead", { role: "rowgroup" }, h("tr", { role: "row" },
            h("th", { scope: "col", role: "columnheader" }, "State"),
            h("th", { scope: "col", role: "columnheader" }, "Controller"),
            h("th", { scope: "col", role: "columnheader" }, "Now"),
            h("th", { scope: "col", role: "columnheader", class: "owl-strip-cell" }, `Last ${HOURS} hours`),
            h("th", { scope: "col", role: "columnheader" }, "Signal"))),
          tbody)));
  }

  hero();
  const seen = new Set();
  for (const c of cards) {
    seen.add(c.thing.id);
    let row = rows.get(c.thing.id);
    if (!row) {
      row = makeRow(c);
      rows.set(c.thing.id, row);
    }

    tbody.append(row.tr);
    updateRow(c);
  }

  for (const [id, row] of rows) {
    if (!seen.has(id)) {
      row.tr.remove();
      rows.delete(id);
    }
  }
}

/** The answer first: how many are online, then each one that is not well, by name. */
function hero() {
  const connected = cards.filter((c) => c.thing.lastSeen);
  const online = cards.filter((c) => c.thing.online);
  const notes = [];
  for (const c of cards) {
    const st = stateOf(c.thing);
    if (st.key === "fault") {
      notes.push({ dot: st.dot, name: c.thing.name, id: c.thing.id, words: `needs you: ${c.thing.problems[0]}` });
    } else if (st.key === "offline") {
      notes.push({ dot: st.dot, name: c.thing.name, id: c.thing.id, words: `is offline since ${fmt.moment(c.thing.lastSeen)}` });
    } else if (st.key === "never") {
      notes.push({ dot: st.dot, name: c.thing.name, id: c.thing.id, words: "has not connected yet: its page says how" });
    }
  }

  const key = JSON.stringify([online.length, cards.length, notes]);
  if (key === heroKey) {
    return;
  }

  heroKey = key;
  const figure = h("div", { class: "owl-hero-figure" }, String(online.length), " ",
    h("small", null, `of ${cards.length} online`));
  const list = h("ul", { class: "owl-hero-notes" });
  if (notes.length === 0) {
    list.append(h("li", null, h("span", { class: "owl-dot is-online", "aria-hidden": "true" }),
      connected.length === cards.length ? "Everything works." : "Everything that has connected works."));
  }

  for (const n of notes) {
    list.append(h("li", null, h("span", { class: "owl-dot " + n.dot, "aria-hidden": "true" }),
      h("span", null, h("a", { href: `/thing.html?id=${n.id}`, class: "fw-semibold" }, n.name), " ", n.words)));
  }

  fill(heroBox, figure, list);
}

function makeRow(c) {
  const link = h("a", { class: "owl-name", href: `/thing.html?id=${c.thing.id}` });
  const row = {
    tr: h("tr", { role: "row" }),
    state: h("td", { role: "cell" }),
    name: h("td", { role: "cell", class: "owl-name-cell" }),
    link,
    about: h("div", { class: "owl-small owl-muted" }),
    now: h("td", { role: "cell", class: "owl-now-cell" }),
    strip: h("td", { role: "cell", class: "owl-strip-cell" }),
    signal: h("td", { role: "cell", class: "owl-signal-cell owl-num owl-small text-nowrap" }),
  };
  row.name.append(link, row.about);
  row.tr.append(row.state, row.name, row.now, row.strip, row.signal);
  // The whole row opens the controller; the name is the link a keyboard reaches.
  row.tr.addEventListener("click", (e) => {
    if (!(e.target instanceof Element) || !e.target.closest("a, button")) {
      location.assign(link.href);
    }
  });
  return row;
}

function updateRow(c) {
  const row = rows.get(c.thing.id);
  if (!row) {
    return;
  }

  const t = c.thing;
  const st = stateOf(t);
  const mySpans = spans.get(t.id) || [];
  const last = mySpans[mySpans.length - 1];
  const onlineFrom = t.online && last ? last.from : null;
  fill(row.state, badge(st), h("div", { class: "owl-small owl-muted" }, st.key === "fault" ? t.problems[0] : since(t, onlineFrom)));
  if (row.link.textContent !== t.name) {
    row.link.textContent = t.name;
  }

  // The board's name often begins with its chip's ("ESP32-C3 SuperMini"): then the board says both.
  const chip = t.chip ? (cat.chip(t.chip) || { title: t.chip }).title : "";
  const both = chip && t.board && t.board.startsWith(chip);
  fill(row.about, [both ? null : chip, t.board, t.devices > 0 ? fmt.count(t.devices, "device") : null].filter((x) => x).join(" · "));
  const values = headline(c.properties);
  fill(row.now, values.length === 0
    ? h("span", { class: "owl-muted owl-small" }, t.devices === 0 ? "nothing wired yet" : "no numbers yet")
    : h("div", { class: "owl-now owl-num" + (t.online ? "" : " owl-muted") },
      values.map((p) => h("span", { "data-value": `${p.driver}.${p.name}`, title: `${p.driver}.${p.name}, ${fmt.ago(p.reportedAt)}` },
        fmt.number(p.value, p.unit), h("span", { class: "owl-unit" }, fmt.unit(p.unit))))));
  fill(row.strip, strip(mySpans, stripsFrom, stripsTo));
  fill(row.signal, t.online && t.rssi ? [bars(t.rssi), ` ${t.rssi} dBm`] : h("span", { class: "owl-muted" }, "—"));
}

/** A value came: the card holds it, and the row's number changes with a short light. */
function onValue(e) {
  const c = cards.find((x) => x.thing.id === e.thing);
  if (!c) {
    return;
  }

  const p = c.properties.find((x) => x.driver === e.driver && x.name === e.name);
  if (!p) {
    later(load, 300);
    return;
  }

  p.value = e.value;
  p.reportedAt = e.at;
  c.thing.lastSeen = e.at;
  if (e.driver === "sys" && e.name === "rssi") {
    c.thing.rssi = Number(e.value) || null;
  }

  updateRow(c);
  const row = rows.get(c.thing.id);
  const el = row && row.now.querySelector(`[data-value="${CSS.escape(`${e.driver}.${e.name}`)}"]`);
  if (el) {
    el.classList.add("owl-flash");
  }
}

function empty() {
  return h("section", { class: "owl-empty owl-card" },
    owl(),
    h("h2", { class: "h4" }, "No controllers yet"),
    h("p", { class: "owl-muted" },
      "Add one: give it a name and say which chip it is. The panel then shows its setup line, once - the controller needs it to find this server."),
    h("button", { type: "button", class: "btn btn-primary", onclick: openAdd }, icon("plus"), " Add a controller"));
}

// -- adding a controller -------------------------------------------------------------

let addModal = null;
let addOpener = null;

async function openAdd() {
  if (!addModal) {
    addModal = makeAdd(cat);
    document.body.append(addModal.el);
    // Bootstrap gives the focus back only to a data-bs-toggle button: it goes back to what had it here, or to the
    // page's main part when the list was drawn again without it
    addModal.el.addEventListener("hidden.bs.modal", () => {
      const back = addOpener && addOpener.isConnected ? addOpener : document.getElementById("main");
      back?.focus();
    });
  }

  addModal.reset();
  addOpener = document.activeElement;
  bootstrap().Modal.getOrCreateInstance(addModal.el).show();
}

function makeAdd(cat) {
  const name = h("input", { class: "form-control", id: "add-name", maxlength: 40, required: true, autocomplete: "off",
    "aria-describedby": "add-name-help add-name-error" });
  const nameError = h("div", { class: "invalid-feedback", id: "add-name-error" });
  const chip = h("select", { class: "form-select", id: "add-chip", "aria-describedby": "add-chip-help" },
    cat.chips.filter((c) => !c.partner).map((c) => h("option", { value: c.id }, c.title)));
  // A board OWLOS knows comes with its chip and its wiring; any other board is wired in the panel
  const ANY_BOARD = "Any other board: its devices are added in its Wiring, pin by pin.";
  const board = h("select", { class: "form-select", id: "add-board", "aria-describedby": "add-board-help" },
    h("option", { value: "" }, "Any board"),
    cat.boards.map((b) => h("option", { value: b.id }, b.title)));
  const boardHelp = h("div", { class: "form-text", id: "add-board-help" }, ANY_BOARD);
  const ANY_CHIP = "As printed on the module; the panel offers its own pins for the wiring. It can be changed later.";
  const chipHelp = h("div", { class: "form-text", id: "add-chip-help" }, ANY_CHIP);
  board.addEventListener("change", () => {
    const b = cat.board(board.value);
    if (b) {
      chip.value = b.chip;
    }

    chip.disabled = Boolean(b);
    boardHelp.textContent = b ? b.about : ANY_BOARD;
    chipHelp.textContent = b ? `The chip of the ${b.title} board.` : ANY_CHIP;
  });
  const failure = h("div", { class: "alert alert-danger d-none", role: "alert" });
  const submit = h("button", { type: "submit", class: "btn btn-primary" }, "Add it");
  const form = h("form", { novalidate: true },
    h("div", { class: "modal-body" },
      h("div", { class: "mb-3" },
        h("label", { class: "form-label", for: "add-name" }, "Name"),
        name,
        h("div", { class: "form-text", id: "add-name-help" }, "Where it is or what it does: Kitchen, Greenhouse pump."),
        nameError),
      h("div", { class: "mb-3" },
        h("label", { class: "form-label", for: "add-board" }, "Board"),
        board,
        boardHelp),
      h("div", { class: "mb-3" },
        h("label", { class: "form-label", for: "add-chip" }, "Chip"),
        chip,
        chipHelp),
      failure),
    h("div", { class: "modal-footer" },
      h("button", { type: "button", class: "btn btn-outline-secondary", "data-bs-dismiss": "modal" }, "Cancel"),
      submit));
  const done = h("div", { class: "d-none" });
  const el = h("div", { class: "modal fade", id: "add", tabindex: "-1", "aria-labelledby": "add-title", "aria-hidden": "true" },
    h("div", { class: "modal-dialog modal-dialog-centered" },
      h("div", { class: "modal-content" },
        h("div", { class: "modal-header" },
          h("h2", { class: "modal-title h5", id: "add-title" }, "Add a controller"),
          h("button", { type: "button", class: "btn-close", "data-bs-dismiss": "modal", "aria-label": "Close" })),
        form,
        done)));
  el.addEventListener("shown.bs.modal", () => name.focus());
  form.addEventListener("submit", async (e) => {
    e.preventDefault();
    failure.classList.add("d-none");
    name.classList.remove("is-invalid");
    if (name.value.trim().length === 0) {
      name.classList.add("is-invalid");
      nameError.textContent = "Give it a name.";
      name.focus();
      return;
    }

    submit.disabled = true;
    try {
      const b = cat.board(board.value);
      const added = await api.post("/api/things", { name: name.value.trim(), chip: b ? b.chip : chip.value });
      let wired = null;
      if (b) {
        // the board's wiring as the panel would send it; refused, the controller is there and its page can wire it
        try {
          await api.put(`/api/things/${added.thing.id}/wiring`, { chip: b.chip, devices: b.devices });
          wired = `, wired as ${b.title}`;
        } catch (e) {
          wired = `. Its wiring as ${b.title} was not kept (${e.message}): its page can wire it`;
        }
      }

      showLine(added, wired);
      later(load, 0);
    } catch (err) {
      if (err.code === "bad_name") {
        name.classList.add("is-invalid");
        nameError.textContent = err.message;
        name.focus();
      } else {
        failure.textContent = err.message;
        failure.classList.remove("d-none");
      }
    } finally {
      submit.disabled = false;
    }
  });

  function showLine(added, wired) {
    const copy = h("button", { type: "button", class: "btn btn-outline-secondary btn-sm" }, icon("copy"), " Copy");
    copy.addEventListener("click", async () => {
      try {
        await navigator.clipboard.writeText(added.setupLine);
        copy.textContent = "Copied";
      } catch {
        copy.textContent = "Select it and copy";
      }
    });
    // Over USB the panel puts the firmware on it and hands it the line and the WiFi: nothing to copy
    const usb = usbWorks()
      ? h("button", { type: "button", class: "btn btn-primary" }, icon("usb"), " Set it up over USB")
      : null;
    usb?.addEventListener("click", async () => {
      // a double click opens one dialog: the second click comes while the first loads it
      if (usb.disabled) {
        return;
      }
      usb.disabled = true;
      const { setUpOverUsb } = await import("../usb/setup.js");
      // one dialog at a time: the USB one opens once this one has gone
      el.addEventListener("hidden.bs.modal", () => setUpOverUsb({ thing: added.thing, line: added.setupLine, chips: cat.chips, signer: added.signer }), { once: true });
      bootstrap().Modal.getInstance(el)?.hide();
    });
    // the form has gone with the focus in it: the focus goes to what comes next, which says what happened
    const close = h("button", { type: "button", class: usb ? "btn btn-outline-secondary" : "btn btn-primary", "data-bs-dismiss": "modal" }, "Done");
    const next = usb || close;
    next.setAttribute("aria-describedby", "add-done-lead");
    form.classList.add("d-none");
    fill(done,
      h("div", { class: "modal-body" },
        h("p", { id: "add-done-lead" }, h("strong", null, added.thing.name), ` is added${wired ?? ""}. Its setup line - shown this once:`),
        h("p", { class: "owl-secret p-2 border rounded bg-body-tertiary" }, added.setupLine),
        h("p", null, copy),
        h("p", { class: "owl-small owl-muted mb-0" },
          usb
            ? "Plugged into this computer, the panel sets it up over the cable: the firmware, this line and the WiFi. " +
              "By hand, the OWLOS firmware takes this line over its USB console. "
            : `${USB_NEEDS} By hand, the OWLOS firmware takes this line over its USB console. `,
          "Keep it to yourself: it is the controller's key. Lost it? Its page makes a new one.")),
      h("div", { class: "modal-footer" },
        h("a", { class: "btn btn-outline-secondary", href: `/thing.html?id=${added.thing.id}` }, "Open its page"),
        usb,
        close));
    done.classList.remove("d-none");
    next.focus();
  }

  return {
    el,
    reset() {
      form.reset();
      chip.disabled = false;
      boardHelp.textContent = ANY_BOARD;
      chipHelp.textContent = ANY_CHIP;
      name.classList.remove("is-invalid");
      failure.classList.add("d-none");
      form.classList.remove("d-none");
      done.classList.add("d-none");
      fill(done);
    },
  };
}

// -- one call at a time, a little later ---------------------------------------------

const timers = new Map();

function later(fn, ms) {
  clearTimeout(timers.get(fn));
  timers.set(fn, setTimeout(fn, ms));
}
