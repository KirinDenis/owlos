// A controller's wiring (docs/ARCHITECTURE.md 3): which devices are on which
// pins, as the person says it; one firmware runs them all. For each pin the
// form offers only the chip's pins that can do what it needs and says why a
// pin is taken; the server checks the whole wiring again, and its refusal is
// shown at the field it is about.

import { h, fill, icon } from "./dom.js";
import { api } from "./api.js";
import { modal, ask } from "./dialog.js";
import { say } from "./shell.js";

const KINDS = [["sensor", "Sensors"], ["actuator", "Actuators"], ["display", "Displays"], ["link", "Links"]];
const ID_SHAPE = /^[a-z][a-z0-9_]{0,31}$/;
// The options that say where a device is on its pins, shown with them: an I2C address, an input of a converter.
const WHERE = ["address", "channel"];

/** Can this pin do what the role needs? The browser's half of the server's check (WiringCheck). */
function fits(chip, pin, can) {
  const pwmList = chip.pins.some((p) => p.pwm);
  if (can === "in") {
    return !pin.analogOnly;
  }

  if (can === "out") {
    return !pin.inputOnly && !pin.analogOnly;
  }

  if (can === "analog") {
    return pin.analog;
  }

  if (can === "pwm") {
    return !pin.inputOnly && !pin.analogOnly && (!pwmList || pin.pwm);
  }

  return true;
}

function toRequest(d) {
  return { id: d.id, driver: d.driver, title: d.title, place: d.place, pins: d.pins, options: d.options };
}

/**
 * The wiring card: its devices, the chip's pins, the dialog that adds or
 * changes a device. onSaved gets the wiring the server kept.
 */
export function mountWiring(section, { thingId, cat, onSaved }) {
  let wiring = null;
  let thing = null;
  const openMaps = new Set();
  const status = h("span", { class: "owl-state owl-small" });
  const chipBox = h("span", { class: "owl-small d-inline-flex align-items-center gap-2" });
  const add = h("button", { type: "button", class: "btn btn-sm btn-primary ms-auto" }, icon("plus"), " Add a device");
  const failure = h("div", { class: "alert alert-danger d-none", role: "alert" });
  const body = h("div");
  add.addEventListener("click", () => openDevice(null));
  fill(section,
    h("header", null, h("h3", null, "Wiring"), status, chipBox, add),
    h("div", { class: "owl-body" }, failure, body));

  const devName = (d) => d.title || d.id;
  const ownChip = () => cat.chip(wiring.chip);

  function partner(exceptId = null) {
    return wiring.devices.find((d) => d.driver === "partner" && d.id !== exceptId) || null;
  }

  /** The partner board's chip, from its option "board" (a choice that names the chip). */
  function partnerChip() {
    const p = partner();
    const drv = cat.driver("partner");
    const board = drv && drv.options.find((o) => o.key === "board");
    const choice = p && board && board.values ? board.values.find((v) => v.value === p.options.board) : null;
    return choice && choice.chip ? cat.chip(choice.chip) : null;
  }

  function chipOf(place) {
    return place === "partner" ? partnerChip() : ownChip();
  }

  function roleTitle(d, role) {
    const drv = cat.driver(d.driver);
    const pin = drv && drv.pins.find((p) => p.role === role);
    return pin ? pin.title : role;
  }

  function draw() {
    failure.classList.add("d-none");
    const chip = ownChip();
    const waiting = wiring.devices.length > 0 && !wiring.onBoard;
    if (wiring.devices.length > 0 && wiring.onBoard && thing.lastSeen) {
      fill(status, h("span", { class: "owl-dot is-online", "aria-hidden": "true" }), "on the controller");
    } else if (waiting) {
      fill(status, h("span", { class: "owl-dot is-stale", "aria-hidden": "true" }),
        thing.online ? "the controller is taking it" : "waiting: the controller takes it when it is online");
    } else {
      fill(status);
    }

    if (wiring.chipSaid || !chip) {
      fill(chipBox, chip ? chip.title : wiring.chip, h("span", { class: "owl-muted" }, wiring.chipSaid ? "as the controller says" : ""));
    } else {
      const sel = h("select", { class: "form-select form-select-sm w-auto", id: "wiring-chip", "aria-describedby": "wiring-chip-help" },
        cat.chips.filter((c) => !c.partner).map((c) => h("option", { value: c.id, selected: c.id === wiring.chip }, c.title)));
      sel.addEventListener("change", () => saveAll(wiring.devices.map(toRequest), sel.value, `The chip is ${cat.chip(sel.value).title} now.`, () => {
        sel.value = wiring.chip;
      }));
      fill(chipBox, h("label", { for: "wiring-chip", class: "owl-muted" }, "Chip"), sel,
        h("span", { class: "visually-hidden", id: "wiring-chip-help" }, "Until the controller says its chip, it can be changed here"));
    }

    if (wiring.devices.length === 0) {
      // a board OWLOS knows wires it at once; one of another chip only while the controller has not said its own
      const boards = cat.boards.filter((b) => !wiring.chipSaid || b.chip === wiring.chip);
      fill(body,
        h("p", { class: "owl-muted" },
          "Nothing is wired yet. Add the devices on its pins - a sensor, a relay, a display - and the controller runs them: one firmware for all of them."),
        boards.length > 0
          ? h("div", { class: "d-flex flex-wrap align-items-center gap-2 mb-3" },
            h("span", null, "Or wire it as a board OWLOS knows:"),
            boards.map((b) => {
              const go = h("button", { type: "button", class: "btn btn-sm btn-outline-primary" }, b.title);
              go.addEventListener("click", () => wireAs(b));
              return go;
            }))
          : null,
        chip ? pinMap(chip, "own") : null);
      return;
    }

    const rows = wiring.devices.map((d, i) => {
      const drv = cat.driver(d.driver);
      const placeChip = chipOf(d.place);
      const pins = Object.entries(d.pins).map(([role, gpio]) => {
        const note = wiring.notes.find((n) => n.device === d.id && n.role === role);
        return h("li", null,
          h("span", { class: "owl-muted" }, `${roleTitle(d, role)}: `),
          placeChip ? (placeChip.pins.find((p) => p.gpio === gpio) || { name: `GPIO ${gpio}` }).name : `GPIO ${gpio}`,
          note ? h("div", { class: "text-warning-emphasis" }, note.note) : null);
      });
      // where on its pins it is: which chip on a bus, which input of a converter (three devices on one ADS1115)
      for (const key of WHERE) {
        const o = drv && drv.options.find((x) => x.key === key);
        const choice = o && o.values ? o.values.find((v) => v.value === d.options[key]) : null;
        if (choice) {
          pins.push(h("li", null, h("span", { class: "owl-muted" }, `${o.title}: `), choice.title));
        }
      }
      const change = h("button", { type: "button", class: "btn btn-sm btn-outline-secondary", "aria-label": `Change ${devName(d)}` }, "Change");
      const remove = h("button", { type: "button", class: "btn btn-sm btn-outline-secondary", "aria-label": `Remove ${devName(d)}` }, "Remove");
      change.addEventListener("click", () => openDevice(i));
      remove.addEventListener("click", () => removeDevice(i));
      const tr = h("tr", { "data-device": d.id },
        h("td", null, h("div", { class: "fw-semibold" }, devName(d)), d.title ? h("div", { class: "owl-small owl-muted" }, d.id) : null),
        h("td", null, drv ? cat.short(d.driver) : d.driver,
          d.place === "partner" ? h("div", { class: "owl-small owl-muted" }, "on the partner's pins") : null),
        h("td", null, h("ul", { class: "list-unstyled mb-0 owl-small" }, pins)),
        h("td", { class: "text-end text-nowrap" }, h("div", { class: "d-inline-flex gap-2" }, change, remove)));
      tr.addEventListener("mouseenter", () => hot(d.id, true));
      tr.addEventListener("mouseleave", () => hot(d.id, false));
      tr.addEventListener("focusin", () => hot(d.id, true));
      tr.addEventListener("focusout", () => hot(d.id, false));
      return tr;
    });
    const p = partnerChip();
    fill(body,
      h("div", { class: "table-responsive" },
        h("table", { class: "table align-middle mb-0", "aria-label": "The devices on the controller's pins" },
          h("thead", null, h("tr", null,
            h("th", { scope: "col" }, "Device"),
            h("th", { scope: "col" }, "What it is"),
            h("th", { scope: "col" }, "Pins"),
            h("th", { scope: "col" }, h("span", { class: "visually-hidden" }, "Change or remove")))),
          h("tbody", null, rows))),
      chip ? pinMap(chip, "own") : null,
      p ? pinMap(p, "partner") : null);
  }

  /** The chip's pins as a map: who has each, which are reserved and why, which have a catch. */
  function pinMap(chip, place) {
    let taken = 0;
    let free = 0;
    const noted = [];
    const cells = chip.pins.map((pin) => {
      const users = [];
      for (const d of wiring.devices) {
        if ((d.place || "own") !== place) {
          continue;
        }

        for (const [role, gpio] of Object.entries(d.pins)) {
          if (gpio === pin.gpio) {
            users.push(`${devName(d)} ${roleTitle(d, role)}`);
          }
        }
      }

      if (users.length > 0) {
        taken++;
      } else if (!pin.reserved) {
        free++;
      }

      if (pin.note && !pin.reserved) {
        noted.push(pin);
      }

      const ids = wiring.devices.filter((d) => (d.place || "own") === place && Object.values(d.pins).includes(pin.gpio)).map((d) => d.id);
      const caught = pin.note;
      const cls = "owl-pin" + (users.length > 0 ? " is-taken" : "") + (pin.reserved ? " is-reserved" : "") + (caught ? " is-noted" : "");
      const words = users.length > 0 ? users.join(", ") : pin.reserved ? "reserved" : "free";
      return h("li", { class: cls, "data-devices": ids.join(" "), title: pin.reserved || caught || null },
        h("b", null, pin.name, caught && !pin.reserved ? h("span", { "aria-hidden": "true" }, " *") : null),
        h("span", { class: users.length > 0 ? "" : "owl-muted" }, words));
    });
    const reserved = chip.pins.filter((p) => p.reserved);
    const why = [...new Set(reserved.map((p) => p.reserved))];
    const map = h("details", { class: "mt-3", open: openMaps.has(place) },
      h("summary", null, `The pins of the ${place === "partner" ? "partner, " : ""}${chip.title}: ${taken} taken, ${free} free`),
      h("ul", { class: "owl-pins list-unstyled mt-2 mb-2", "data-place": place, "aria-label": `The pins of the ${chip.title}` }, cells),
      noted.length > 0 ? h("div", { class: "owl-small" },
        h("div", { class: "owl-muted" }, "* Pins with a catch: they can be used, mind this."),
        h("ul", { class: "mb-1" }, noted.map((p) => h("li", null, h("b", null, p.name), ` - ${p.note}`)))) : null,
      why.length > 0 ? h("div", { class: "owl-small owl-muted" }, "Reserved: ", why.join("; "), ".") : null);
    // A map the person opened stays open when the card is drawn again (a live change).
    map.addEventListener("toggle", () => {
      if (map.open) {
        openMaps.add(place);
      } else {
        openMaps.delete(place);
      }
    });
    return map;
  }

  function hot(deviceId, on) {
    for (const el of section.querySelectorAll(".owl-pin")) {
      if (el.dataset.devices.split(" ").includes(deviceId)) {
        el.classList.toggle("is-hot", on);
      }
    }
  }

  /** The whole wiring to the server; it is kept only if every device fits. */
  async function saveAll(devices, chip, words, undo) {
    failure.classList.add("d-none");
    try {
      const w = await api.put(`/api/things/${thingId}/wiring`, { chip, devices });
      say(words);
      onSaved(w);
      return true;
    } catch (e) {
      const lines = e.problems ? e.problems.map((p) => (p.device ? `${p.device}: ${p.message}` : p.message)) : [e.message];
      fill(failure, h("strong", null, e.problems ? e.message : "Not saved"), h("ul", { class: "mb-0 mt-1" }, lines.map((l) => h("li", null, l))));
      failure.classList.remove("d-none");
      if (undo) {
        undo();
      }

      return false;
    }
  }

  /** The wiring of a board OWLOS knows, after a yes: its devices on its pins, and its chip. */
  async function wireAs(b) {
    const chipWords = b.chip === wiring.chip ? "" : ` The chip becomes ${cat.chip(b.chip).title}.`;
    const sure = await ask(`Wire it as ${b.title}?`,
      `Its ${b.devices.length} devices go on the pins the board has them on: ${b.devices.map(devName).join(", ")}.${chipWords} ` +
      "Each can be changed or removed after, like any device.", "Wire it");
    if (sure) {
      await saveAll(b.devices.map(toRequest), b.chip, `Wired as ${b.title}.`, null);
    }
  }

  async function removeDevice(i) {
    const d = wiring.devices[i];
    const sure = await ask(`Remove ${devName(d)}?`,
      "It leaves the wiring; the controller stops running it once it takes the new wiring. It can be added again.", "Remove");
    if (!sure) {
      return;
    }

    // by its id, in the wiring as it is now: one changed while the question was open has another device at that place
    if (!wiring.devices.some((x) => x.id === d.id)) {
      say(`${devName(d)} is not in the wiring any more.`);
      return;
    }

    const devices = wiring.devices.filter((x) => x.id !== d.id).map(toRequest);
    await saveAll(devices, wiring.chip, `${devName(d)} is removed from the wiring.`, null);
  }

  // -- the device dialog --------------------------------------------------------------

  let dlg = null;
  let current = null;

  function openDevice(index) {
    if (!dlg) {
      dlg = modal("", { form: true, size: "modal-lg" });
      dlg.form.addEventListener("submit", (e) => {
        e.preventDefault();
        current.save();
      });
      dlg.el.addEventListener("shown.bs.modal", () => {
        const first = dlg.body.querySelector("select:not([disabled]), input");
        if (first) {
          first.focus();
        }
      });
    }

    current = deviceForm(index === null ? null : wiring.devices[index]);
    dlg.open();
  }

  function deviceForm(existing) {
    const controls = new Map();
    const general = h("div", { class: "alert alert-danger d-none", role: "alert" });
    const fieldsBox = h("div");
    const submit = h("button", { type: "submit", class: "btn btn-primary" }, existing ? "Save" : "Add it");
    const editing = existing !== null;
    dlg.titleEl.textContent = editing ? `Change ${devName(existing)}` : "Add a device";

    const offered = cat.drivers.filter((d) => d.id !== "partner" || !partner(editing ? existing.id : null));
    const driver = h("select", { class: "form-select", disabled: editing },
      h("option", { value: "" }, "Choose what it is"),
      KINDS.map(([kind, word]) => h("optgroup", { label: word },
        offered.filter((d) => d.kind === kind).map((d) => h("option", { value: d.id, selected: editing && d.id === existing.driver }, d.title)))));
    driver.addEventListener("change", () => fields());
    let place = editing ? existing.place || "own" : "own";

    function control(field, label, el, help, wrap = "mb-3") {
      const fid = `dev-${field.replace(".", "-")}`;
      el.id = fid;
      const err = h("div", { class: "invalid-feedback", id: `${fid}-error` });
      el.setAttribute("aria-describedby", [help ? `${fid}-help` : null, `${fid}-error`].filter((x) => x).join(" "));
      controls.set(field, { el, err });
      return h("div", { class: wrap },
        h("label", { class: "form-label", for: fid }, label),
        el,
        help ? h("div", { class: "form-text", id: `${fid}-help` }, help) : null,
        err);
    }

    function wrong(field, message) {
      const c = controls.get(field);
      if (!c) {
        return false;
      }

      c.el.classList.add("is-invalid");
      c.err.textContent = message;
      return true;
    }

    function clearErrors() {
      for (const c of controls.values()) {
        c.el.classList.remove("is-invalid");
        c.err.textContent = "";
      }

      general.classList.add("d-none");
    }

    /** The first free id of the driver's name: dht1, dht2; bh1750_1 when the name ends in a digit. */
    function freeId(drv) {
      const base = drv.id.replace(/[^a-z0-9_]/g, "");
      const joint = /[0-9]$/.test(base) ? "_" : "";
      for (let n = 1; ; n++) {
        const id = `${base}${joint}${n}`;
        if (!wiring.devices.some((d) => d.id === id)) {
          return id;
        }
      }
    }

    /** The pins another device has: the device and the pin's role, unless it is this bus's pin of the same role. */
    function takenBy(placeNow, gpio, cp) {
      for (const d of wiring.devices) {
        if ((editing && d.id === existing.id) || (d.place || "own") !== placeNow) {
          continue;
        }

        for (const [role, g] of Object.entries(d.pins)) {
          if (g !== gpio) {
            continue;
          }

          const drv = cat.driver(d.driver);
          const theirs = drv && drv.pins.find((p) => p.role === role);
          if (theirs && theirs.bus && cp.bus === theirs.bus && role === cp.role) {
            continue;
          }

          return `${devName(d)} ${roleTitle(d, role)}`;
        }
      }

      return null;
    }

    /** A bus's pin some device has already: a new device on the bus shares it. */
    function busPin(placeNow, cp) {
      for (const d of wiring.devices) {
        const drv = cat.driver(d.driver);
        const theirs = drv && drv.pins.find((p) => p.role === cp.role);
        if ((d.place || "own") === placeNow && theirs && theirs.bus === cp.bus && d.pins[cp.role] !== undefined) {
          return d.pins[cp.role];
        }
      }

      return null;
    }

    function pinSelect(drv, cp, chip, chosen) {
      const sel = h("select", { class: "form-select" }, h("option", { value: "" }, cp.optional ? "Not connected" : "Choose a pin"));
      const fixed = chip.i2c && cp.bus === "i2c" ? (cp.role === "sda" ? chip.i2c.sda : cp.role === "scl" ? chip.i2c.scl : null) : null;
      for (const pin of chip.pins) {
        if (pin.reserved || (fixed !== null && pin.gpio !== fixed) || !cp.can.every((c) => fits(chip, pin, c))) {
          continue;
        }

        const owner = takenBy(place, pin.gpio, cp);
        const words = owner ? `${pin.name} - taken: ${owner}` : pin.note ? `${pin.name} - ${pin.note}` : pin.name;
        sel.append(h("option", { value: pin.gpio, disabled: owner !== null, selected: (chosen ?? fixed) === pin.gpio }, words));
      }

      return sel;
    }

    /** The fields of the chosen driver: its id and title, its place, its pins, its options. */
    function fields() {
      for (const key of [...controls.keys()]) {
        if (key !== "driver") {
          controls.delete(key);
        }
      }

      const drv = cat.driver(driver.value);
      if (!drv) {
        fill(fieldsBox);
        return;
      }

      const id = h("input", { class: "form-control", value: editing ? existing.id : freeId(drv), maxlength: 32, autocomplete: "off", spellcheck: "false" });
      // Left empty, the panel names the device by its id (devName): the id is its placeholder.
      const name = h("input", { class: "form-control", value: editing ? existing.title || "" : "", maxlength: 40, autocomplete: "off",
        placeholder: id.value });
      id.addEventListener("input", () => { name.placeholder = id.value; });
      const canPartner = partner(editing ? existing.id : null) && (drv.kind === "sensor" || drv.kind === "actuator");
      if (!canPartner) {
        place = "own";
      }

      const placeSel = canPartner ? h("select", { class: "form-select" },
        h("option", { value: "own", selected: place === "own" }, "The controller's own pins"),
        h("option", { value: "partner", selected: place === "partner" }, "The partner's pins")) : null;
      const pinsBox = h("div", { class: "row g-3" });
      const chosen = {};
      const drawPins = () => {
        const chip = chipOf(place);
        fill(pinsBox, drv.pins.map((cp) => {
          const at = editing && existing.place === place ? existing.pins[cp.role] : busPin(place, cp);
          const sel = pinSelect(drv, cp, chip, chosen[cp.role] ?? at ?? null);
          sel.addEventListener("change", () => {
            chosen[cp.role] = sel.value === "" ? null : Number(sel.value);
          });
          const needs = cp.can.map((c) => ({ in: "an input", out: "an output", analog: "an analog input", pwm: "PWM" }[c] || c)).join(" and ");
          const help = cp.bus ? `${needs}, shared by the devices on its ${cp.bus.toUpperCase()} bus` : needs;
          return h("div", { class: "col-sm-6" },
            control(`pins.${cp.role}`, cp.optional ? `${cp.title} (optional)` : cp.title, sel, `${help[0].toUpperCase()}${help.slice(1)}.`, ""));
        }));
      };
      if (placeSel) {
        placeSel.addEventListener("change", () => {
          place = placeSel.value;
          drawPins();
        });
      }

      drawPins();
      const options = drv.options.map((o) => {
        const value = editing && existing.options[o.key] !== undefined ? existing.options[o.key] : o.default;
        const el = o.values
          ? h("select", { class: "form-select" }, o.values.map((v) => h("option", { value: v.value, selected: v.value === value }, v.title)))
          : h("input", { class: "form-control", type: "number", inputmode: "numeric", step: 1, min: o.min, max: o.max, value });
        const help = o.values ? null : `${o.min} to ${o.max}`;
        return h("div", { class: "col-sm-6" }, control(`options.${o.key}`, o.title, el, help, ""));
      });
      fill(fieldsBox,
        h("div", { class: "row g-3 mb-3" },
          h("div", { class: "col-sm-6" }, control("title", "Title", name, "As the panel shows it: Kitchen air. Left empty, the panel shows its id.", "")),
          h("div", { class: "col-sm-6" }, control("id", "Id", id, "A short word for its values: air.temperature.", ""))),
        placeSel ? control("place", "Wired to", placeSel, "A sensor or a relay can be on the partner board's pins.") : null,
        drv.pins.length > 0 ? h("fieldset", { class: "mb-3" }, h("legend", { class: "h6" }, "Pins"), pinsBox) : null,
        options.length > 0 ? h("fieldset", { class: "mb-1" }, h("legend", { class: "h6" }, "Settings"), h("div", { class: "row g-3" }, options)) : null);
    }

    fill(dlg.body, control("driver", "What it is", driver, null), fieldsBox, general);
    fill(dlg.foot, h("button", { type: "button", class: "btn btn-outline-secondary", "data-bs-dismiss": "modal" }, "Cancel"), submit);
    fields();

    async function save() {
      clearErrors();
      const drv = cat.driver(driver.value);
      if (!drv) {
        wrong("driver", "Choose what it is.");
        controls.get("driver").el.focus();
        return;
      }

      const id = controls.get("id").el.value.trim();
      if (!ID_SHAPE.test(id)) {
        wrong("id", "A short word of small letters, digits and _, starting with a letter: dht1, kitchen_relay.");
        controls.get("id").el.focus();
        return;
      }

      const pins = {};
      for (const cp of drv.pins) {
        const v = controls.get(`pins.${cp.role}`).el.value;
        if (v !== "") {
          pins[cp.role] = Number(v);
        } else if (!cp.optional) {
          wrong(`pins.${cp.role}`, `Choose the pin for ${cp.title}.`);
          controls.get(`pins.${cp.role}`).el.focus();
          return;
        }
      }

      const options = {};
      for (const o of drv.options) {
        const raw = controls.get(`options.${o.key}`).el.value.trim();
        const v = Number(raw);
        if (raw === "" || !Number.isInteger(v)) {
          wrong(`options.${o.key}`, `${o.title}: a whole number${o.min !== null && o.min !== undefined ? `, ${o.min} to ${o.max}` : ""}.`);
          controls.get(`options.${o.key}`).el.focus();
          return;
        }

        options[o.key] = v;
      }

      const title = controls.get("title").el.value.trim();
      const request = { id, driver: drv.id, title: title || null, place, pins, options };
      const devices = wiring.devices.map(toRequest);
      if (editing) {
        // by its id, in the wiring as it is now: one changed while the dialog was open has another device at its old place
        const at = wiring.devices.findIndex((x) => x.id === existing.id);
        if (at < 0) {
          fill(general, `${devName(existing)} is not in the wiring any more: close this, and add it again if it is wanted.`);
          general.classList.remove("d-none");
          return;
        }

        devices[at] = request;
      } else {
        devices.push(request);
      }

      submit.disabled = true;
      try {
        const w = await api.put(`/api/things/${thingId}/wiring`, { chip: wiring.chip, devices });
        dlg.close();
        say(editing ? `${title || id} is changed.` : `${title || id} is added to the wiring.`);
        onSaved(w);
      } catch (e) {
        const rest = [];
        for (const p of e.problems || []) {
          const mine = p.device === id || p.device === "";
          if (!(mine && wrong(p.field, p.message))) {
            rest.push(p.device && p.device !== id ? `${p.device}: ${p.message}` : p.message);
          }
        }

        if (!e.problems) {
          rest.push(e.message);
        }

        if (rest.length > 0) {
          fill(general, h("ul", { class: "mb-0" }, rest.map((l) => h("li", null, l))));
          general.classList.remove("d-none");
        }

        const first = dlg.body.querySelector(".is-invalid");
        if (first) {
          first.focus();
        }
      } finally {
        submit.disabled = false;
      }
    }

    return { save };
  }

  return {
    show(w, t) {
      wiring = w;
      thing = t;
      draw();
    },
  };
}
