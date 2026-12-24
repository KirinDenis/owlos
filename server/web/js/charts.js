// The panel's own small graphs (docs/ARCHITECTURE.md 7, the dataviz method):
// a sparkline of the day under a value, a strip of a controller's times online.
// One data colour (the series blue); status colours only for state; thin
// marks; a gap where there was no reading, never a line across it. A hairline
// and a tooltip on hover - and the same facts in words beside each graph, so
// the hover only adds (it never holds a fact alone).
//
// The graphs are drawn in shares of their width (an SVG with no aspect of its
// own, its lines kept 2 px), so they need no measuring and fit any tile.

import { h, s } from "./dom.js";
import * as fmt from "./format.js";

// -- the one tooltip ------------------------------------------------------------

let tip = null;

function showTip(x, y, lines) {
  if (!tip) {
    tip = h("div", { class: "owl-tip", role: "presentation" });
    document.body.append(tip);
  }

  tip.replaceChildren(...lines.map((l, i) => h(i === 0 ? "strong" : "div", null, l)));
  tip.hidden = false;
  const pad = 14;
  const w = tip.offsetWidth;
  const left = x + pad + w > window.innerWidth ? x - pad - w : x + pad;
  tip.style.left = `${Math.max(4, left)}px`;
  tip.style.top = `${Math.max(4, y - tip.offsetHeight - 8)}px`;
}

function hideTip() {
  if (tip) {
    tip.hidden = true;
  }
}

// -- a sparkline ------------------------------------------------------------------

/**
 * A day of one number: the steps' averages as a line with a faint wash under
 * it, a gap where a step had no reading, a dot at the value now. For a bool,
 * a row of steps, darker the longer it was on.
 * series: { type, unit, points: [{ at, avg, min, max }] }; from, to: Dates; now: the value now (a number) or null.
 */
export function sparkline(series, from, to, now, label) {
  const box = h("div", { class: "owl-spark", role: "img", "aria-label": sparkWords(series, label) });
  if (!series || series.points.length === 0) {
    box.classList.add("is-empty");
    return box;
  }

  const t0 = from.getTime();
  const span = to.getTime() - t0;
  const xOf = (at) => Math.min(1, Math.max(0, (new Date(at).getTime() - t0) / span));
  const pts = series.points;
  if (series.type === "bool") {
    // Steps next to each other with the same share (in tenths) are one run:
    // a day on is one bar, not a comb of its steps.
    const row = h("div", { class: "owl-steps" });
    const step = stepMs(pts, span);
    const stepShare = step / span;
    let run = null;
    const close = () => {
      if (run && run.tenth > 0) {
        const bar = h("span", { class: "is-on" });
        bar.style.left = `${(run.from - stepShare / 2) * 100}%`;
        bar.style.width = `${(run.to - run.from + stepShare) * 100}%`;
        bar.style.opacity = String(0.3 + 0.07 * run.tenth);
        row.append(bar);
      }
    };
    for (let i = 0; i < pts.length; i++) {
      const p = pts[i];
      const tenth = Math.round(p.avg * 10);
      const x = xOf(p.at);
      const next = i > 0 && new Date(p.at) - new Date(pts[i - 1].at) <= step * 1.5;
      if (run && next && run.tenth === tenth) {
        run.to = x;
      } else {
        close();
        run = { from: x, to: x, tenth };
      }
    }

    close();

    box.append(row);
    hover(box, (x) => {
      const p = nearest(pts, x, xOf);
      return [`${fmt.clock(p.at)}`, p.avg > 0 ? `on ${Math.round(p.avg * 100)} % of the step` : "off"];
    });
    return box;
  }

  let lo = Math.min(...pts.map((p) => p.avg));
  let hi = Math.max(...pts.map((p) => p.avg));
  if (typeof now === "number" && Number.isFinite(now)) {
    lo = Math.min(lo, now);
    hi = Math.max(hi, now);
  }

  if (hi - lo < 1e-9) {
    lo -= 1;
    hi += 1;
  }

  // 0..100 tall, the line kept between 8 and 92 so the dot and the stroke fit.
  const yOf = (v) => 92 - ((v - lo) / (hi - lo)) * 84;
  const gap = stepMs(pts, span) * 1.6;
  const runs = [];
  let run = [];
  for (let i = 0; i < pts.length; i++) {
    if (i > 0 && new Date(pts[i].at) - new Date(pts[i - 1].at) > gap) {
      runs.push(run);
      run = [];
    }

    run.push(pts[i]);
  }

  runs.push(run);
  let line = "";
  let wash = "";
  for (const r of runs) {
    const coords = r.map((p) => `${(xOf(p.at) * 1000).toFixed(1)},${yOf(p.avg).toFixed(2)}`);
    if (r.length === 1) {
      // A lone step: a short flat line, so it can be seen.
      const x = xOf(r[0].at) * 1000;
      const y = yOf(r[0].avg).toFixed(2);
      line += `M${(x - 4).toFixed(1)},${y}L${(x + 4).toFixed(1)},${y}`;
      continue;
    }

    line += `M${coords.join("L")}`;
    const first = (xOf(r[0].at) * 1000).toFixed(1);
    const last = (xOf(r[r.length - 1].at) * 1000).toFixed(1);
    wash += `M${first},100L${coords.join("L")}L${last},100Z`;
  }

  box.append(s("svg", { viewBox: "0 0 1000 100", preserveAspectRatio: "none", "aria-hidden": "true", focusable: "false" },
    s("path", { class: "owl-wash", d: wash }),
    s("path", { class: "owl-line", d: line, "vector-effect": "non-scaling-stroke" })));
  if (typeof now === "number" && Number.isFinite(now)) {
    const dot = h("span", { class: "owl-end", "aria-hidden": "true" });
    dot.style.top = `${yOf(now)}%`;
    box.append(dot);
  }

  const hair = h("span", { class: "owl-hair", hidden: true, "aria-hidden": "true" });
  box.append(hair);
  hover(box, (x) => {
    const p = nearest(pts, x, xOf);
    hair.hidden = false;
    hair.style.left = `${xOf(p.at) * 100}%`;
    const u = fmt.unit(series.unit);
    const range = p.max - p.min > 1e-9 ? `${fmt.number(p.min, series.unit)} to ${fmt.number(p.max, series.unit)} ${u}` : null;
    return [`${fmt.number(p.avg, series.unit)} ${u}`.trim(), fmt.clock(p.at), range];
  }, () => {
    hair.hidden = true;
  });
  return box;
}

/** The lowest and highest of the day, for the words beside the graph. */
export function dayRange(series) {
  if (!series || series.points.length === 0) {
    return null;
  }

  return { min: Math.min(...series.points.map((p) => p.min)), max: Math.max(...series.points.map((p) => p.max)) };
}

function sparkWords(series, label) {
  if (!series || series.points.length === 0) {
    return `${label}: no history yet`;
  }

  if (series.type === "bool") {
    const on = series.points.filter((p) => p.avg > 0).length;
    return `${label}: on in ${on} of ${series.points.length} steps of the last day`;
  }

  const r = dayRange(series);
  const u = fmt.unit(series.unit);
  return `${label}, the last day: from ${fmt.number(r.min, series.unit)} to ${fmt.number(r.max, series.unit)} ${u}`;
}

/** The length of one step, from the closest two points (or the whole span when there is one point). */
function stepMs(pts, span) {
  let best = span;
  for (let i = 1; i < pts.length; i++) {
    best = Math.min(best, new Date(pts[i].at) - new Date(pts[i - 1].at));
  }

  return Math.max(1, best);
}

function nearest(pts, x, xOf) {
  let best = pts[0];
  for (const p of pts) {
    if (Math.abs(xOf(p.at) - x) < Math.abs(xOf(best.at) - x)) {
      best = p;
    }
  }

  return best;
}

/** A hairline's and a tooltip's life on an element: the share across it where the pointer is. */
function hover(el, words, leave) {
  el.addEventListener("pointermove", (e) => {
    const r = el.getBoundingClientRect();
    const x = (e.clientX - r.left) / Math.max(1, r.width);
    const lines = words(Math.min(1, Math.max(0, x))).filter((l) => l);
    showTip(e.clientX, r.top, lines);
  });
  el.addEventListener("pointerleave", () => {
    hideTip();
    if (leave) {
      leave();
    }
  });
}

// -- a strip of times online ---------------------------------------------------------

/**
 * When a controller was online in a window: green where it was, the grey
 * track where it was not, a tick where it restarted (red when nobody chose
 * the restart: a crash, a hang, a brownout). Days marks a midnight each day.
 * spans: [{ from, to, restarted, fault }]; from, to: Dates.
 */
export function strip(spans, from, to, { days = false } = {}) {
  const t0 = from.getTime();
  const total = to.getTime() - t0;
  const xOf = (at) => Math.min(1, Math.max(0, (new Date(at).getTime() - t0) / total));
  let onMs = 0;
  let restarts = 0;
  let faults = 0;
  const box = h("div", { class: "owl-strip" + (days ? " has-days" : ""), role: "img" });
  box.append(h("span", { class: "owl-track" }));
  for (const sp of spans) {
    const a = xOf(sp.from);
    const b = xOf(sp.to);
    onMs += (b - a) * total;
    const bar = h("span", { class: "owl-on" });
    bar.style.left = `${a * 100}%`;
    bar.style.width = `${Math.max(0.15, (b - a) * 100)}%`;
    box.append(bar);
    if (sp.restarted) {
      restarts++;
      faults += sp.fault ? 1 : 0;
      const tick = h("span", { class: "owl-mark " + (sp.fault ? "is-fault" : "is-restart") });
      tick.style.left = `${a * 100}%`;
      box.append(tick);
    }
  }

  if (days) {
    const first = new Date(from);
    first.setHours(24, 0, 0, 0);
    for (let d = first; d < to; d = new Date(d.getFullYear(), d.getMonth(), d.getDate() + 1)) {
      const x = xOf(d);
      const line = h("span", { class: "owl-day" });
      line.style.left = `${x * 100}%`;
      box.append(line);
      if (x < 0.97) {
        const word = h("span", { class: "owl-day-word" }, fmt.weekday(d));
        word.style.left = `${x * 100}%`;
        box.append(word);
      }
    }
  }

  const hours = Math.round(total / 3600000);
  const restartWords = restarts === 0 ? "no restarts" : `${fmt.count(restarts, "restart")}${faults > 0 ? `, ${faults} of them a fault` : ""}`;
  box.setAttribute("aria-label", `Online ${fmt.span(onMs / 1000)} of the last ${hours} hours; ${restartWords}`);
  hover(box, (x) => {
    const at = t0 + x * total;
    const sp = spans.find((p) => new Date(p.from).getTime() <= at && at <= new Date(p.to).getTime());
    if (sp) {
      const lines = [`Online ${fmt.moment(sp.from)} to ${fmt.moment(sp.to)}`, fmt.span((new Date(sp.to) - new Date(sp.from)) / 1000)];
      if (sp.restarted) {
        lines.push(sp.fault ? "began with a fault restart" : "began with a restart");
      }

      return lines;
    }

    const before = spans.filter((p) => new Date(p.to).getTime() < at).pop();
    const after = spans.find((p) => new Date(p.from).getTime() > at);
    const a = before ? before.to : from;
    const b = after ? after.from : to;
    return [`Offline ${fmt.moment(a)} to ${fmt.moment(b)}`, fmt.span((new Date(b) - new Date(a)) / 1000)];
  });
  return box;
}

/** The share of the window online, 0..1. */
export function onlineShare(spans, from, to) {
  const total = to - from;
  let on = 0;
  for (const sp of spans) {
    on += Math.max(0, Math.min(to, new Date(sp.to)) - Math.max(from, new Date(sp.from)));
  }

  return total > 0 ? on / total : 0;
}

// -- a graph with its axes ----------------------------------------------------------------

/** The decimals a step is written with: 2.5 has one, 0.25 two, 5 none. */
function decimalsOf(step) {
  const text = String(Number(step.toPrecision(6)));
  const dot = text.indexOf(".");
  return dot < 0 ? 0 : Math.min(3, text.length - dot - 1);
}

/** Ticks a person reads at once: steps of 1, 2, 2.5 or 5 times a power of ten, about four of them. */
function niceTicks(lo, hi, about = 4) {
  const raw = (hi - lo) / about;
  const power = Math.pow(10, Math.floor(Math.log10(raw)));
  const step = [1, 2, 2.5, 5, 10].map((m) => m * power).find((s) => s >= raw) || 10 * power;
  const first = Math.floor(lo / step) * step;
  const last = Math.ceil(hi / step) * step;
  const ticks = [];
  for (let v = first; v <= last + step / 2; v += step) {
    ticks.push(Math.round(v / step) * step);
  }

  return ticks;
}

const MINUTE = 60000;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;
const TIME_STEPS = [MINUTE, 5 * MINUTE, 10 * MINUTE, 15 * MINUTE, 30 * MINUTE, HOUR, 2 * HOUR, 3 * HOUR, 6 * HOUR, 12 * HOUR,
  DAY, 2 * DAY, 7 * DAY, 14 * DAY];

/** The times along the bottom: on the hour, at midnight - five or so, at the reader's own clock. */
function timeTicks(from, to, about = 5) {
  const span = to - from;
  const step = TIME_STEPS.find((s) => span / s <= about + 1) || 30 * DAY;
  const ticks = [];
  let t = new Date(from);
  if (step >= DAY) {
    t.setHours(24, 0, 0, 0);
  } else {
    // The next whole step of the day: 14:00, 14:15...
    const midnight = new Date(t.getFullYear(), t.getMonth(), t.getDate()).getTime();
    t = new Date(midnight + Math.ceil((t.getTime() - midnight) / step) * step);
  }

  for (; t < to; t = step >= DAY ? new Date(t.getFullYear(), t.getMonth(), t.getDate() + step / DAY) : new Date(t.getTime() + step)) {
    ticks.push(new Date(t));
  }

  const words = (d) => (span <= 36 * HOUR ? fmt.clock(d) : span <= 14 * DAY ? `${fmt.weekday(d)} ${d.getDate()}` : fmt.date(d));
  return ticks.map((d) => ({ at: d, words: words(d) }));
}

/** A step's time in words: its moment, or its two ends when it is long. */
function stepWords(at, stepMsLong) {
  if (stepMsLong <= 10 * MINUTE) {
    return fmt.moment(at);
  }

  const a = new Date(new Date(at).getTime() - stepMsLong / 2);
  const b = new Date(new Date(at).getTime() + stepMsLong / 2);
  return `${fmt.moment(a)} to ${fmt.clock(b)}`;
}

/**
 * One value over a span, with its axes: the steps' averages as the line, their
 * lowest to highest as a band behind it, a gap where there was no reading; a
 * switch as columns of the share of each step it was on. A crosshair and a
 * tooltip on hover; the same numbers in a table beside it on the value's page.
 * series: { type, unit, points: [{ at, avg, min, max, count }] }; from, to: Dates;
 * step: the length of one step in ms (the span over the points asked for);
 * xTicks, yTicks: about how many times and numbers the axes carry (fewer in a small tile).
 */
export function chart(series, from, to, { label = "", empty = "No readings in this span.", step = 0, xTicks = 5, yTicks = 4 } = {}) {
  const box = h("div", { class: "owl-chart", role: "img" });
  const pts = series ? series.points : [];
  if (pts.length === 0) {
    box.classList.add("is-empty");
    box.setAttribute("aria-label", `${label}: ${empty}`);
    box.append(h("div", { class: "owl-chart-empty" }, empty));
    return box;
  }

  const t0 = from.getTime();
  const span = to.getTime() - t0;
  const xOf = (at) => Math.min(1, Math.max(0, (new Date(at).getTime() - t0) / span));
  const stepLength = step > 0 ? step : stepMs(pts, span);
  const isBool = series.type === "bool";
  const u = fmt.unit(series.unit);

  let lo = 0;
  let hi = 1;
  if (!isBool) {
    lo = Math.min(...pts.map((p) => p.min));
    hi = Math.max(...pts.map((p) => p.max));
    if (hi - lo < 1e-9) {
      lo -= 1;
      hi += 1;
    }
  }

  const ticks = isBool ? (yTicks < 3 ? [0, 1] : [0, 0.5, 1]) : niceTicks(lo, hi, yTicks);
  const yLo = ticks[0];
  const yHi = ticks[ticks.length - 1];
  const yOf = (v) => (1 - (v - yLo) / (yHi - yLo)) * 1000;          // 0..1000 down the plot
  // A tick has the decimals of its step: 20, 22.5, 25 - not 20.0.
  const tickStep = ticks.length > 1 ? ticks[1] - ticks[0] : 1;
  const tickDecimals = decimalsOf(tickStep);
  const tickWords = (v) => (isBool ? `${Math.round(v * 100)} %`
    : `${v.toLocaleString(fmt.LOCALE, { minimumFractionDigits: tickDecimals, maximumFractionDigits: tickDecimals })} ${u}`.trim());

  const plot = h("div", { class: "owl-chart-plot" });
  const yAxis = h("div", { class: "owl-chart-y", "aria-hidden": "true" });
  const xAxis = h("div", { class: "owl-chart-x", "aria-hidden": "true" });
  let widest = 0;
  for (const v of ticks) {
    const words = tickWords(v);
    widest = Math.max(widest, words.length);
    const top = yOf(v) / 10;
    const line = h("span", { class: "owl-grid-line" + (v === yLo ? " is-base" : "") });
    line.style.top = `${top}%`;
    plot.append(line);
    const word = h("span", null, words);
    word.style.top = `${top}%`;
    yAxis.append(word);
  }

  yAxis.style.width = `${widest + 1.5}ch`;
  for (const t of timeTicks(from, to, xTicks)) {
    const x = xOf(t.at);
    // A time at the very edge would stick out of the graph: the grid says it without its word.
    if (x < 0.04 || x > 0.96) {
      continue;
    }

    const word = h("span", null, t.words);
    word.style.left = `${x * 100}%`;
    xAxis.append(word);
    const line = h("span", { class: "owl-grid-tick" });
    line.style.left = `${x * 100}%`;
    plot.append(line);
  }

  const svg = s("svg", { viewBox: "0 0 1000 1000", preserveAspectRatio: "none", "aria-hidden": "true", focusable: "false" });
  if (isBool) {
    const w = (stepLength / span) * 1000 * 0.86;
    let d = "";
    for (const p of pts) {
      if (p.avg > 0) {
        const x = xOf(p.at) * 1000 - w / 2;
        d += `M${x.toFixed(1)},1000V${yOf(p.avg).toFixed(1)}h${w.toFixed(2)}V1000Z`;
      }
    }

    svg.append(s("path", { class: "owl-columns", d }));
  } else {
    const gap = stepLength * 1.6;
    const runs = [];
    let run = [];
    for (let i = 0; i < pts.length; i++) {
      if (i > 0 && new Date(pts[i].at) - new Date(pts[i - 1].at) > gap) {
        runs.push(run);
        run = [];
      }

      run.push(pts[i]);
    }

    runs.push(run);
    let line = "";
    let band = "";
    const half = (stepLength / span) * 500;
    for (const r of runs) {
      if (r.length === 1) {
        // A lone step: a short line and its band, so it can be seen.
        const x = xOf(r[0].at) * 1000;
        line += `M${(x - half).toFixed(1)},${yOf(r[0].avg).toFixed(1)}h${(2 * half).toFixed(1)}`;
        band += `M${(x - half).toFixed(1)},${yOf(r[0].max).toFixed(1)}h${(2 * half).toFixed(1)}V${yOf(r[0].min).toFixed(1)}h${(-2 * half).toFixed(1)}Z`;
        continue;
      }

      line += "M" + r.map((p) => `${(xOf(p.at) * 1000).toFixed(1)},${yOf(p.avg).toFixed(1)}`).join("L");
      band += "M" + r.map((p) => `${(xOf(p.at) * 1000).toFixed(1)},${yOf(p.max).toFixed(1)}`).join("L") + "L" +
        r.slice().reverse().map((p) => `${(xOf(p.at) * 1000).toFixed(1)},${yOf(p.min).toFixed(1)}`).join("L") + "Z";
    }

    svg.append(s("path", { class: "owl-band", d: band }), s("path", { class: "owl-line", d: line, "vector-effect": "non-scaling-stroke" }));
  }

  plot.append(svg);
  const hair = h("span", { class: "owl-hair", hidden: true, "aria-hidden": "true" });
  const dot = h("span", { class: "owl-hover-dot", hidden: true, "aria-hidden": "true" });
  plot.append(hair, dot);
  box.append(yAxis, plot, h("span"), xAxis);

  hover(plot, (x) => {
    const p = nearest(pts, x, xOf);
    hair.hidden = false;
    hair.style.left = `${xOf(p.at) * 100}%`;
    if (isBool) {
      return [p.avg > 0 ? `On ${Math.round(p.avg * 100)} % of the step` : "Off", stepWords(p.at, stepLength)];
    }

    dot.hidden = false;
    dot.style.left = `${xOf(p.at) * 100}%`;
    dot.style.top = `${yOf(p.avg) / 10}%`;
    const range = p.max - p.min > 1e-9 ? `lowest ${fmt.number(p.min, series.unit)}, highest ${fmt.number(p.max, series.unit)}` : null;
    return [`${fmt.number(p.avg, series.unit)} ${u}`.trim(), stepWords(p.at, stepLength), range, fmt.count(p.count, "reading")];
  }, () => {
    hair.hidden = true;
    dot.hidden = true;
  });

  const all = summary(series);
  box.setAttribute("aria-label", isBool
    ? `${label}: on ${Math.round(all.share * 100)} % of the time shown`
    : `${label}: from ${fmt.number(all.min, series.unit)} to ${fmt.number(all.max, series.unit)} ${u}, on average ${fmt.number(all.avg, series.unit)} ${u}`);
  return box;
}

/**
 * A span's lowest, highest and average (each step weighed by its readings), its
 * readings, and for a bool its share on: the steps' shares averaged, as the
 * tiles say it ("On 40 % of the day").
 */
export function summary(series) {
  const pts = series ? series.points : [];
  if (pts.length === 0) {
    return null;
  }

  const count = pts.reduce((n, p) => n + p.count, 0);
  const avg = pts.reduce((sum, p) => sum + p.avg * p.count, 0) / Math.max(1, count);
  return {
    min: Math.min(...pts.map((p) => p.min)),
    max: Math.max(...pts.map((p) => p.max)),
    avg,
    share: pts.reduce((sum, p) => sum + p.avg, 0) / pts.length,
    count,
  };
}

// -- a gauge ---------------------------------------------------------------------------------

/**
 * A number on a half dial between its two ends (a dashboard's gauge): the arc
 * filled up to the value, the number inside it, the ends at its feet - one
 * picture, so it grows with its tile as one. A value outside the ends fills
 * the arc to that end and is said as it is.
 */
export function gauge(value, lo, hi, unitOf, label) {
  const v = Number(value);
  const known = value !== "" && value !== null && value !== undefined && Number.isFinite(v);
  const share = known ? Math.min(1, Math.max(0, (v - lo) / (hi - lo))) : 0;
  const r = 80;
  const cx = 100;
  const cy = 96;
  const at = (k) => {
    const a = Math.PI * (1 - k);
    return `${(cx + r * Math.cos(a)).toFixed(2)},${(cy - r * Math.sin(a)).toFixed(2)}`;
  };
  const arc = (k) => `M${at(0)}A${r},${r} 0 0 1 ${at(k)}`;
  const u = fmt.unit(unitOf);
  const words = known ? `${fmt.number(v, unitOf)} ${u}`.trim() : "no value yet";
  const ends = `${fmt.number(lo, unitOf)} to ${fmt.number(hi, unitOf)} ${u}`.trim();
  return h("div", { class: "owl-gauge", role: "img", "aria-label": `${label}: ${words}, on a dial from ${ends}` },
    s("svg", { viewBox: "0 0 200 120", "aria-hidden": "true", focusable: "false" },
      s("path", { class: "owl-gauge-track", d: arc(1) }),
      share > 0.001 ? s("path", { class: "owl-gauge-fill", d: arc(share) }) : null,
      s("text", { class: "owl-gauge-value", x: cx, y: 90, "text-anchor": "middle" },
        known ? fmt.number(v, unitOf) : "\u2014",
        u ? s("tspan", { class: "owl-gauge-unit", dx: 3 }, u) : null),
      s("text", { class: "owl-gauge-end", x: cx - r, y: 117, "text-anchor": "middle" }, fmt.number(lo, unitOf)),
      s("text", { class: "owl-gauge-end", x: cx + r, y: 117, "text-anchor": "middle" }, fmt.number(hi, unitOf))));
}
