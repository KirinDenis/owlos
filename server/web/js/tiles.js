// A value's tile, the same on a controller's page and on a dashboard
// (docs/ARCHITECTURE.md 7): the number big with its unit and its age, its day
// under it, the day's range in words. A value the person sets shows its
// control instead - a switch, a slider, a number or a colour - and says
// "waiting" until the controller has done it. The day under a number or a
// switch is a link to the value's own page, its history.

import { h, fill } from "./dom.js";
import { api } from "./api.js";
import * as fmt from "./format.js";
import { sparkline, dayRange } from "./charts.js";
import { say } from "./shell.js";

// Each control's id, unique on the page: a dashboard may show one value twice.
let controlSeq = 0;

const BOOL_WORDS = {
  motion: ["Motion", "No motion"],
  pressed: ["Pressed", "Released"],
  online: ["Online", "Offline"],
  on: ["On", "Off"],
};

/** A wish the controller has not carried out yet. */
export function waiting(p) {
  return p.desired !== null && p.desired !== undefined && p.desired !== p.value;
}

/** The words of a bool: [true, false]. */
export function boolWords(name) {
  return BOOL_WORDS[name] || ["Yes", "No"];
}

/** A value as the person reads it: "21.5 °C", "On", the text itself. */
export function shownValue(p, value) {
  if (p.type === "bool") {
    return boolWords(p.name)[value === "true" ? 0 : 1];
  }

  if (p.type === "text") {
    return value;
  }

  return `${fmt.number(value, p.unit)} ${fmt.unit(p.unit)}`.trim();
}

/** A share of the day in whole per cent: the steps' averages of a bool. */
export function dayShare(s) {
  if (!s || s.points.length === 0) {
    return null;
  }

  const share = s.points.reduce((sum, x) => sum + x.avg, 0) / s.points.length;
  return Math.round(share * 100);
}

/** The value's own page: its history over an hour to a month. */
export function historyHref(thingId, p) {
  return `/value.html?thing=${encodeURIComponent(thingId)}&driver=${encodeURIComponent(p.driver)}&name=${encodeURIComponent(p.name)}`;
}

/**
 * One value's tile. p: the property (the tile keeps it and draws what it holds now);
 * meta: the driver's word on the value (title, min, max) or null;
 * ctx: { thingId, label, control (show the control of a value the person sets),
 *        online(): the controller is online, series(): the day's series or null,
 *        from(), to(): the day's ends }.
 * Returns { p, key, label, box, draw(flash) }.
 */
export function valueTile(p, meta, ctx) {
  const t = { p, meta, label: ctx.label || (meta ? meta.title : p.name), box: h("div", { class: "owl-tile" }), ctx };
  t.key = `${p.driver}.${p.name}`;
  if (ctx.control && p.access === "write") {
    writeTile(t);
  } else {
    readTile(t);
  }

  return t;
}

function age(p) {
  return h("span", { class: "owl-num owl-age", title: fmt.full(p.reportedAt) }, fmt.ago(p.reportedAt));
}

/** The day under the value, as a link to its history (a text has neither). */
function dayGraph(t, now) {
  const p = t.p;
  const graph = sparkline(t.ctx.series(), t.ctx.from(), t.ctx.to(), now, t.label);
  return h("a", { class: "owl-spark-link", href: historyHref(t.ctx.thingId, p), "aria-label": `${t.label}: its history` }, graph);
}

function flashIt(el) {
  if (el) {
    el.classList.remove("owl-flash");
    void el.offsetWidth;
    el.classList.add("owl-flash");
  }
}

/** A value the controller reports: the number big, its day under it, its range in words. */
function readTile(t) {
  const value = h("div");
  const spark = h("div", { class: "owl-tile-spark" });
  const foot = h("div", { class: "owl-tile-foot" });
  const label = h("div", { class: "owl-tile-label" });
  t.box.append(label, value, spark, foot);
  t.draw = (flash) => {
    const p = t.p;
    const s = t.ctx.series();
    t.box.classList.toggle("owl-stale", !t.ctx.online());
    fill(label, h("span", { class: "owl-tile-name" }, t.label), age(p));
    if (p.type === "bool") {
      fill(value, h("div", { class: "owl-tile-word" }, shownValue(p, p.value)));
      const share = dayShare(s);
      fill(foot, share === null ? "no history yet" : `${boolWords(p.name)[0]} ${share} % of the day`);
    } else if (p.type === "text") {
      fill(value, h("div", { class: "owl-tile-word text-break" }, p.value));
      fill(foot);
    } else {
      fill(value, h("div", { class: "owl-tile-value owl-num" }, fmt.number(p.value, p.unit), h("span", { class: "owl-unit" }, fmt.unit(p.unit))));
      const r = dayRange(s);
      fill(foot, r ? `Day ${fmt.number(r.min, p.unit)} to ${fmt.number(r.max, p.unit)} ${fmt.unit(p.unit)}` : "no history yet");
    }

    if (p.type !== "text") {
      fill(spark, dayGraph(t, p.type === "bool" ? null : Number(p.value)));
    }

    if (flash) {
      flashIt(value.firstElementChild);
    }
  };
}

/** A value the person sets: a switch, a slider, a number or a colour; "waiting" until the controller says it did it. */
function writeTile(t) {
  const p0 = t.p;
  const fid = `set-${++controlSeq}`;
  const label = h("div", { class: "owl-tile-label" });
  const wait = h("div", { class: "owl-tile-foot", "aria-live": "polite" });
  const spark = h("div", { class: "owl-tile-spark" });
  const error = h("div", { class: "owl-small text-danger-emphasis" });
  let input = null;
  let shown = null;
  let dragging = false;

  const send = async (raw) => {
    fill(error);
    try {
      const r = await api.put(`/api/things/${t.ctx.thingId}/properties/${encodeURIComponent(t.p.driver)}/${encodeURIComponent(t.p.name)}`, { value: raw });
      // A controller on UDP may carry the wish out before this answer comes:
      // its live value is then newer than the answer's, and stays.
      const newer = new Date(t.p.reportedAt) > new Date(r.reportedAt);
      Object.assign(t.p, r, newer ? { value: t.p.value, reportedAt: t.p.reportedAt } : {});
      if (t.p.desired === t.p.value) {
        t.p.desired = null;
        t.p.desiredAt = null;
      }

      t.draw(false);
      say(waiting(t.p) ? `${t.label}: ${shownValue(t.p, raw)} sent; waiting for the controller` : `${t.label}: ${shownValue(t.p, t.p.value)}`);
    } catch (e) {
      fill(error, e.message);
      t.draw(false);
    }
  };

  const meta = t.meta;
  if (p0.type === "bool") {
    input = h("input", { class: "form-check-input", type: "checkbox", role: "switch", id: fid, "aria-label": t.label });
    shown = h("label", { class: "form-check-label", for: fid });
    input.addEventListener("change", () => send(input.checked ? "true" : "false"));
    t.box.append(label, h("div", { class: "form-check form-switch" }, input, shown));
  } else if (p0.type === "int" && meta && typeof meta.min === "number" && typeof meta.max === "number" && meta.max - meta.min <= 1000) {
    shown = h("output", { class: "owl-tile-value owl-num", for: fid });
    input = h("input", { class: "form-range mt-2", type: "range", id: fid, min: meta.min, max: meta.max, step: 1 });
    input.addEventListener("pointerdown", () => {
      dragging = true;
    });
    input.addEventListener("input", () => {
      fill(shown, fmt.number(input.value, t.p.unit), h("span", { class: "owl-unit" }, fmt.unit(t.p.unit)));
      input.setAttribute("aria-valuetext", shownValue(t.p, input.value));
    });
    input.addEventListener("change", () => {
      dragging = false;
      send(input.value);
    });
    t.box.append(label, shown, input);
  } else {
    // A number with wide ends (a beep's milliseconds), a colour, or any text: typed, then Set.
    const isColour = p0.type === "text" && p0.name === "color";
    input = isColour
      ? h("input", { class: "form-control form-control-color", type: "color", id: fid })
      : h("input", { class: "form-control", id: fid, type: p0.type === "text" ? "text" : "number", maxlength: p0.type === "text" ? 64 : null,
        step: p0.type === "float" ? "any" : 1, min: meta ? meta.min : null, max: meta ? meta.max : null });
    const go = h("button", { class: "btn btn-outline-primary", type: "submit" }, "Set");
    const form = h("form", { class: "input-group mt-2", novalidate: true }, input, go);
    form.addEventListener("submit", (e) => {
      e.preventDefault();
      send(isColour ? input.value.toLowerCase() : input.value.trim());
    });
    shown = h("div", { class: "owl-tile-word owl-num" });
    t.box.append(label, shown, form);
  }

  t.box.append(error, wait, spark);
  t.draw = (flash) => {
    const p = t.p;
    const online = t.ctx.online();
    const wanted = waiting(p) ? p.desired : p.value;
    t.box.classList.toggle("owl-stale", !online && !waiting(p));
    fill(label, p.type === "bool" ? h("span", { class: "owl-tile-name" }, t.label) : h("label", { class: "owl-tile-name", for: fid }, t.label), age(p));
    if (p.type === "bool") {
      input.checked = wanted === "true";
      fill(shown, boolWords(p.name)[wanted === "true" ? 0 : 1]);
    } else if (input.type === "range") {
      if (!dragging && document.activeElement !== input) {
        input.value = wanted;
        fill(shown, fmt.number(wanted, p.unit), h("span", { class: "owl-unit" }, fmt.unit(p.unit)));
        input.setAttribute("aria-valuetext", shownValue(p, wanted));
      }
    } else {
      fill(shown, p.value === "" ? "—" : shownValue(p, p.value));
      if (document.activeElement !== input) {
        input.value = input.type === "color" ? (/^#[0-9a-f]{6}$/i.test(wanted) ? wanted : "#ffffff") : wanted;
      }
    }

    const s = t.ctx.series();
    if (waiting(p)) {
      fill(wait, h("span", { class: "owl-wait" },
        online ? `Waiting for the controller: ${shownValue(p, p.desired)}` : `Waiting: it gets ${shownValue(p, p.desired)} when it is online`));
    } else if (p.type === "bool") {
      const share = dayShare(s);
      fill(wait, share === null ? "" : `${boolWords(p.name)[0]} ${share} % of the day`);
    } else {
      const r = dayRange(s);
      fill(wait, r && p.type !== "text" ? `Day ${fmt.number(r.min, p.unit)} to ${fmt.number(r.max, p.unit)} ${fmt.unit(p.unit)}` : "");
    }

    if (p.type !== "text") {
      fill(spark, dayGraph(t, p.type === "bool" ? null : Number(p.value)));
    }

    if (flash) {
      flashIt(shown);
    }
  };
}
