// The firmware this server builds for a controller (docs/ARCHITECTURE.md 11.4), on the controller's page:
// Build makes the OWLOS firmware for its chip with its displays' screens built in, so the controller draws
// them itself and the server sends it values, never pictures. The build's log comes as it is made
// (GET /api/builds/{id}/log); a finished build is written to the board over USB, its WiFi and its setup
// line kept, or sent over the air (POST /api/builds/{id}/send, docs/PROTOCOL.md 12) to a controller that
// takes this server's firmware - one a firmware was written to over USB from this panel, which gave it
// this server's signer. The firmware it runs says which build it is: 0.1.0+3fa2c1d09e8b.

import { h, fill, icon, busyButton } from "./dom.js";
import { api } from "./api.js";
import * as fmt from "./format.js";
import { usbWorks, USB_NEEDS } from "./usb/can.js";

const LOG_LINES = 400;
const NINJA_STEP = /^\[(\d+)\/(\d+)\]/;

/**
 * The card's body. show(thing) after every read of the controller; heard() for a live "build" event of
 * it, heardUpdate(e) for an "update" (e.name the update, e.value its state, e.driver the bytes the
 * controller has); again() when the live stream is back; hold(words) while a build would not hold what the person sees
 * (a screen not saved yet: Build waits, the words say why), hold(null) after. cat: the catalog, to name a chip.
 */
export function mountBuilds(body, { thingId, cat }) {
  let thing = null;
  let list = null;
  let stream = null;
  let streamOf = "";
  let step = null;
  let asking = false;
  let held = null;
  let reading = 0;
  let sending = false;
  let opening = false;                                 // the firmware's USB dialog is being opened
  let airError = "";
  const lines = [];

  const intro = h("p", { class: "owl-small owl-muted" },
    "Built here, its firmware holds its screens: it draws them itself, and the server sends it values, not pictures.");
  const state = h("p", { class: "mb-1", role: "status", "aria-live": "polite" });
  const runs = h("p", { class: "owl-small mb-1" });
  const from = h("p", { class: "owl-small owl-muted mb-0" });
  const bar = h("div", { class: "progress-bar", style: "width: 0%" });
  const meter = h("div", { class: "progress mt-2", role: "progressbar", "aria-label": "Building", "aria-valuemin": "0", "aria-valuemax": "100",
    "aria-valuenow": "0", hidden: true }, bar);
  // over the air: what became of the last firmware sent, and its bytes going while it goes
  const airState = h("p", { class: "mb-1 mt-2", role: "status", "aria-live": "polite", hidden: true });
  const airBar = h("div", { class: "progress-bar", style: "width: 0%" });
  const airMeter = h("div", { class: "progress", role: "progressbar", "aria-label": "Sending over the air", "aria-valuemin": "0",
    "aria-valuemax": "100", "aria-valuenow": "0", hidden: true }, airBar);
  const airBytes = h("p", { class: "owl-small owl-muted mt-1 mb-0", hidden: true });
  const buildButton = h("button", { type: "button", class: "btn btn-outline-primary" }, "Build its firmware");
  const airLabel = document.createTextNode(" Send it over the air");
  const airButton = h("button", { type: "button", class: "btn btn-primary", hidden: true }, icon("air"), airLabel);
  const writeButton = h("button", { type: "button", class: "btn btn-primary", hidden: true }, icon("usb"), " Write it over USB");
  const signerText = h("code");
  const airNote = h("p", { class: "owl-small owl-muted mt-2 mb-0", hidden: true },
    "It takes firmware over the air once one was written to it over USB from this panel, which gives it this server's signer. " +
    "Its own console takes the signer too: OWLOS SET ", signerText);
  const usbNote = h("p", { class: "owl-small owl-muted mt-2 mb-0", hidden: true }, USB_NEEDS);
  const heldNote = h("p", { class: "owl-small text-warning-emphasis mt-2 mb-0", id: `builds-held-${thingId}`, hidden: true });
  buildButton.setAttribute("aria-describedby", heldNote.id);
  const logText = h("pre", { class: "owl-log mb-0" });
  const log = h("details", { class: "mt-3", hidden: true }, h("summary", { class: "owl-small" }, "What the build said"), logText);
  fill(body, intro, state, runs, from, meter, airState, airMeter, airBytes,
    h("div", { class: "d-flex flex-wrap gap-2 mt-2" }, airButton, writeButton, buildButton), heldNote, airNote, usbNote, log);

  buildButton.addEventListener("click", start);
  airButton.addEventListener("click", send);
  writeButton.addEventListener("click", write);

  function latest() {
    return list && list.builds.length > 0 ? list.builds[0] : null;
  }

  /* one sent and not over: the controller has not come back with it yet */
  function going(u) {
    return Boolean(u) && (u.state === "waiting" || u.state === "sending" || u.state === "written");
  }

  /* one the builder has not finished: it waits for the builder, or is being built */
  function building(b) {
    return Boolean(b) && (b.state === "queued" || b.state === "running");
  }

  /* what the controller runs, as its HELLO said */
  function whatItRuns() {
    return thing.firmware ? `OWLOS ${thing.firmware}` : "no OWLOS the server has heard";
  }

  /* the button for the next step is the solid one */
  function primary(button, on) {
    button.classList.toggle("btn-primary", on);
    button.classList.toggle("btn-outline-primary", !on);
  }

  async function read() {
    const mine = ++reading;
    try {
      const got = await api.get(`/api/things/${thingId}/builds`);
      if (mine !== reading) {
        return;
      }
      list = got;
    } catch (e) {
      state.textContent = e.message;
      return;
    }
    const b = latest();
    if (b) {
      follow(b);
    }
    draw();
  }

  function draw() {
    if (!list || !thing) {
      state.textContent = "Reading...";
      return;
    }
    const b = latest();
    state.classList.remove("text-danger");
    runs.textContent = "";
    from.textContent = "";
    meter.hidden = true;
    if (!b) {
      state.textContent = list.can ? `None built yet. It runs ${whatItRuns()}.` : list.why;
    } else if (b.state === "queued") {
      state.textContent = b.ahead > 0
        ? `Waiting for the server's builder: ${fmt.count(b.ahead, "build goes", "builds go")} first.`
        : "Waiting for the server's builder.";
    } else if (b.state === "running") {
      state.textContent = step ? `Building for the ${cat.chipTitle(b.chip)}: step ${step[0]} of ${step[1]}.` : `Building for the ${cat.chipTitle(b.chip)}.`;
      if (step) {
        const pct = Math.min(100, Math.round((step[0] / step[1]) * 100));
        bar.style.width = `${pct}%`;
        meter.setAttribute("aria-valuenow", String(pct));
        meter.hidden = false;
      }
    } else if (b.state === "done") {
      state.textContent = `Built ${fmt.moment(b.finished)}: firmware ${b.version}, ${fmt.bytes(b.size)}` +
        (b.cached ? ", made before from the same inputs." : ".");
      runs.textContent = thing.firmware === b.version
        ? "It runs this firmware."
        : `It runs ${whatItRuns()}: ${list.air ? "send" : "write"} this one to it.`;
      from.textContent = b.commit ? `From the server's sources at ${b.commit.slice(0, 10)}${b.dirty ? ", with changes not committed" : ""}.` : "";
    } else {
      state.textContent = `The build of ${fmt.moment(b.finished || b.created)} did not come right: ${b.error}`;
      state.classList.add("text-danger");
    }
    const on = building(b);
    buildButton.hidden = !list.can;
    // one on its way: the button stays where it is, busy, so the keyboard keeps its place
    busyButton(buildButton, on || asking || held !== null);
    heldNote.hidden = held === null || Boolean(on);
    heldNote.textContent = held || "";
    buildButton.textContent = on ? "Building..." : b ? "Build it again" : "Build its firmware";
    const done = b && b.state === "done";
    drawAir(list.update);
    const flying = going(list.update);
    airButton.hidden = !done || !list.air || (thing.firmware === b.version && !flying);
    busyButton(airButton, sending || flying);
    airLabel.textContent = flying ? " Sending over the air..." : " Send it over the air";
    airNote.hidden = !done || list.air;
    signerText.textContent = `{"signer":"${list.signer}"}`;
    writeButton.hidden = !done || !usbWorks();
    primary(writeButton, airButton.hidden);
    usbNote.hidden = !done || usbWorks();
    primary(buildButton, !done);
    log.hidden = lines.length === 0;
    if (on || (b && b.state === "failed")) {
      log.open = true;
    }
  }

  /* the last firmware sent over the air: waiting for its controller, going, written, or what came of it */
  function drawAir(u) {
    airMeter.hidden = true;
    airBytes.hidden = true;
    airState.classList.remove("text-danger", "text-warning-emphasis");
    if (airError) {
      airState.hidden = false;
      airState.textContent = airError;
      airState.classList.add("text-danger");
      return;
    }
    airState.hidden = !u;
    if (!u) {
      airState.textContent = "";
      return;
    }
    if (u.state === "waiting") {
      airState.textContent = `Over the air: firmware ${u.version} waits for ${thing.name} to take it.`;
    } else if (u.state === "sending") {
      // the words stay while the bytes go: a screen reader hears them once, the meter says how far
      airState.textContent = `Over the air: firmware ${u.version} goes to ${thing.name}.`;
      drawSent(u);
      airMeter.hidden = false;
      airBytes.hidden = false;
    } else if (u.state === "written") {
      airState.textContent = `Over the air: firmware ${u.version} is written. ${thing.name} restarts into it, and keeps it once it reaches this server.`;
    } else if (u.state === "running") {
      // what happened then, not what runs now: the runs line above says that
      airState.textContent = `Sent over the air ${fmt.moment(u.finished)}: ${thing.name} came back with firmware ${u.version}.`;
    } else {
      airState.textContent = `Over the air, firmware ${u.version}: ${u.words}`;
      airState.classList.add(u.state === "went_back" ? "text-warning-emphasis" : "text-danger");
    }
  }

  /* how far the firmware going is: the meter and its bytes */
  function drawSent(u) {
    const pct = u.size > 0 ? Math.min(100, Math.floor((u.sent / u.size) * 100)) : 0;
    const words = `${fmt.bytes(u.sent)} of ${fmt.bytes(u.size)}`;
    airBar.style.width = `${pct}%`;
    airMeter.setAttribute("aria-valuenow", String(pct));
    airMeter.setAttribute("aria-valuetext", words);
    airBytes.textContent = words;
  }

  async function send() {
    const b = latest();
    if (!b || b.state !== "done" || sending || going(list.update)) {
      return;
    }
    sending = true;
    airError = "";
    draw();
    try {
      const made = await api.post(`/api/builds/${b.id}/send`);
      list = { ...list, update: made };
    } catch (e) {
      airError = e.message;
    }
    sending = false;
    draw();
  }

  async function start() {
    const b = latest();
    if (asking || held !== null || building(b)) {
      return;
    }
    asking = true;
    draw();
    let failed = "";
    try {
      const made = await api.post(`/api/things/${thingId}/builds`);
      list = { ...list, builds: [made, ...list.builds.filter((x) => x.id !== made.id)] };
      follow(made);
    } catch (e) {
      failed = e.message;
    }
    asking = false;
    draw();
    if (failed) {
      // after the drawing, which says the build's state
      state.textContent = failed;
      state.classList.add("text-danger");
    }
  }

  async function write() {
    const b = latest();
    if (!b || b.state !== "done" || opening) {
      return;
    }
    // a double click opens one dialog: the second click comes while the first loads it
    opening = true;
    try {
      const { setUpOverUsb } = await import("./usb/setup.js");
      setUpOverUsb({ thing, chips: cat.chips, onPage: true, build: { id: b.id, version: b.version, chip: b.chip }, signer: list.signer });
    } finally {
      opening = false;
    }
  }

  /* the build's log as it is made; a finished build's log comes whole, then the stream ends */
  function follow(b) {
    if (streamOf === b.id) {
      return;
    }
    close();
    streamOf = b.id;
    lines.length = 0;
    step = null;
    logText.textContent = "";
    stream = new EventSource(`/api/builds/${b.id}/log`);
    stream.addEventListener("log", (e) => add(e.data));
    stream.addEventListener("end", (e) => {
      close(true);
      const ended = JSON.parse(e.data);
      if (list) {
        list = { ...list, builds: list.builds.map((x) => (x.id === ended.id ? ended : x)) };
      }
      draw();
    });
    stream.addEventListener("error", () => {
      // the browser opens it again by itself, from where it was; a build that is not there any more ends it
      if (stream && stream.readyState === EventSource.CLOSED) {
        close(true);
      }
    });
  }

  function close(keep = false) {
    if (stream) {
      stream.close();
      stream = null;
    }
    if (!keep) {
      streamOf = "";
    }
  }

  function add(text) {
    const atEnd = logText.scrollTop + logText.clientHeight >= logText.scrollHeight - 4;
    for (const l of text.split("\n")) {
      lines.push(l);
      const m = NINJA_STEP.exec(l);
      if (m) {
        step = [Number(m[1]), Number(m[2])];
      }
    }
    lines.splice(0, Math.max(0, lines.length - LOG_LINES));
    logText.textContent = lines.join("\n");
    if (atEnd) {
      logText.scrollTop = logText.scrollHeight;
    }
    later();
  }

  let timer = 0;
  function later() {
    clearTimeout(timer);
    timer = setTimeout(draw, 250);
  }

  return {
    show(t) {
      const first = thing === null;
      thing = t;
      if (first) {
        read();
      } else {
        draw();
      }
    },
    heard() {
      read();
    },
    heardUpdate(e) {
      const u = list && list.update;
      if (u && u.id === e.name && u.state === e.value) {
        // its bytes go on: only the meter moves, nothing read, and the words a screen reader heard are not said again
        list = { ...list, update: { ...u, sent: Number(e.driver) || 0 } };
        drawSent(list.update);
      } else {
        airError = "";
        read();
      }
    },
    again() {
      close();
      read();
    },
    hold(words) {
      held = words || null;
      draw();
    },
  };
}
