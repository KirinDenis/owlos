// A value's own page (value.html?thing=...&driver=...&name=...): the value now
// and its history over an hour, a day, a week or a month - the line of the
// averages, the band of the lowest to the highest, the span's lowest, highest
// and average, and the very same steps as a table and a CSV file
// (docs/ARCHITECTURE.md 7). The value now changes live; the graph is read
// again as the span moves on.

import { h, fill, byId } from "../dom.js";
import { api, ApiError } from "../api.js";
import * as fmt from "../format.js";
import * as live from "../live.js";
import { chart, summary } from "../charts.js";
import { shell, title, say } from "../shell.js";
import { catalog } from "../catalog.js";
import { stateOf, badge, since } from "../state.js";
import { shownValue, boolWords } from "../tiles.js";

// Each span: its hours, its steps (a minute, 5 minutes, half an hour, 2 hours) and how often it is read again.
const SPANS = [
  { id: "hour", words: "1 hour", hours: 1, points: 60, again: 60 },
  { id: "day", words: "1 day", hours: 24, points: 288, again: 5 * 60 },
  { id: "week", words: "1 week", hours: 24 * 7, points: 336, again: 30 * 60 },
  { id: "month", words: "1 month", hours: 24 * 30, points: 360, again: 60 * 60 },
];

const query = new URLSearchParams(location.search);
const thingId = query.get("thing") || "";
const driver = query.get("driver") || "";
const name = query.get("name") || "";
const main = byId("main");
let span = SPANS.find((x) => x.id === query.get("span")) || SPANS[1];
let card = null;
let p = null;
let meta = null;
let device = null;
let series = null;
let from = new Date();
let to = new Date();
let tableShown = false;
let againTimer = 0;
let seriesAsked = 0;                                   // the latest history asked for: an answer to an older one is not drawn
const view = {};

await shell("controllers", "A value");
await start();

async function start() {
  if (!/^[0-9a-f-]{36}$/i.test(thingId) || !driver || !name) {
    away("No value is chosen.");
    return;
  }

  try {
    const [c, wiring, cat] = await Promise.all([api.get(`/api/things/${thingId}`), api.get(`/api/things/${thingId}/wiring`), catalog()]);
    card = c;
    p = card.properties.find((x) => x.driver === driver && x.name === name) || null;
    device = wiring.devices.find((d) => d.id === driver) || null;
    const drv = device ? cat.driver(device.driver) : null;
    meta = drv ? drv.values.find((v) => v.name === name) || null : null;
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) {
      away("This controller is not here: it may have been deleted.");
    } else if (!(e instanceof ApiError) || e.status !== 401) {
      fill(main, h("div", { class: "alert alert-danger" }, e.message));
    }

    return;
  }

  if (!p) {
    away("The controller has no such value now: its wiring may have changed.");
    return;
  }

  build();
  drawHead();
  if (p.type === "text") {
    fill(view.body, h("p", { class: "owl-muted" }, "A text has no history: only numbers and switches keep one."));
  } else {
    await loadSeries();
  }

  listen();
}

function away(text) {
  fill(main,
    h("div", { class: "alert alert-warning" }, text),
    h("a", { class: "btn btn-outline-primary", href: "/" }, "All controllers"));
}

function valueTitle() {
  return meta ? meta.title : name;
}

function deviceTitle() {
  return device ? (device.title || device.id) : driver;
}

// -- the page ------------------------------------------------------------------------------

function build() {
  title(`${valueTitle()} · ${card.thing.name}`);
  view.now = h("div", { class: "owl-value-now" });
  view.state = h("div", { class: "owl-value-state" });
  view.stats = h("dl", { class: "owl-value-stats" });
  view.graph = h("div", { class: "owl-value-graph" });
  view.tools = h("div", { class: "d-flex flex-wrap gap-2 mt-3" });
  view.table = h("div", { class: "owl-value-table", hidden: true });
  view.body = h("div", null, view.stats, view.graph, view.tools, view.table);

  const spans = h("div", { class: "btn-group", role: "radiogroup", "aria-label": "The span shown" });
  for (const x of SPANS) {
    const rid = `span-${x.id}`;
    const radio = h("input", { class: "btn-check", type: "radio", name: "span", id: rid, autocomplete: "off", checked: x === span });
    radio.addEventListener("change", () => {
      if (radio.checked) {
        span = x;
        const q = new URLSearchParams(location.search);
        q.set("span", x.id);
        history.replaceState(null, "", `?${q}`);
        loadSeries();
      }
    });
    spans.append(radio, h("label", { class: "btn btn-outline-primary", for: rid }, x.words));
  }

  fill(main,
    h("nav", { "aria-label": "Where you are" },
      h("ol", { class: "breadcrumb" },
        h("li", { class: "breadcrumb-item" }, h("a", { href: "/" }, "Controllers")),
        h("li", { class: "breadcrumb-item" }, h("a", { href: `/thing.html?id=${thingId}` }, card.thing.name)),
        h("li", { class: "breadcrumb-item active", "aria-current": "page" }, `${deviceTitle()}: ${valueTitle()}`))),
    h("section", { class: "owl-card", "aria-labelledby": "value-title" },
      h("header", null,
        h("h2", { id: "value-title" }, valueTitle()),
        h("span", { class: "owl-small owl-muted" }, [deviceTitle(), device ? null : "no longer in the wiring"].filter((x) => x).join(" · "))),
      h("div", { class: "owl-body" },
        h("div", { class: "owl-value-head" }, view.now, view.state),
        p.type === "text" ? null : h("div", { class: "mb-3" }, spans),
        view.body)));
}

function drawHead() {
  const st = stateOf(card.thing);
  if (p.type === "bool") {
    fill(view.now, h("span", { class: "owl-value-big" }, shownValue(p, p.value)));
  } else if (p.type === "text") {
    fill(view.now, h("span", { class: "owl-value-big text-break" }, p.value));
  } else {
    fill(view.now, h("span", { class: "owl-value-big owl-num" }, fmt.number(p.value, p.unit), h("span", { class: "owl-unit" }, fmt.unit(p.unit))));
  }

  fill(view.state,
    h("span", { class: "owl-num", title: fmt.full(p.reportedAt) }, `read ${fmt.ago(p.reportedAt)}`),
    h("span", { class: "owl-state-line" }, badge(st), h("span", { class: "owl-muted" }, since(card.thing))));
}

// -- the history ---------------------------------------------------------------------------------

async function loadSeries() {
  clearTimeout(againTimer);
  const mine = ++seriesAsked;
  const asked = span;
  try {
    const list = await api.get(`/api/things/${thingId}/series?hours=${asked.hours}&points=${asked.points}` +
      `&driver=${encodeURIComponent(driver)}&name=${encodeURIComponent(name)}`);
    if (mine !== seriesAsked) {
      return;                                          // another span was chosen meanwhile: its answer draws
    }

    to = new Date();
    from = new Date(to.getTime() - asked.hours * 3600000);
    series = list[0] || null;
    drawHistory();
  } catch (e) {
    if (mine !== seriesAsked || (e instanceof ApiError && e.status === 401)) {
      return;
    }

    fill(view.graph, h("div", { class: "alert alert-warning" }, e.message));
  } finally {
    // one timer: the latest request's, never also an older one's
    if (mine === seriesAsked) {
      againTimer = setTimeout(loadSeries, asked.again * 1000);
    }
  }
}

function drawHistory() {
  const all = summary(series);
  const u = fmt.unit(p.unit);
  const word = (v) => `${fmt.number(v, p.unit)} ${u}`.trim();
  const of = `the last ${span.words.replace(/^1 /, "")}`;
  // Each term with its number, a pair that never breaks apart.
  const pair = (term, value) => h("div", null, h("dt", null, term), h("dd", { class: "owl-num" }, value));
  if (!all) {
    fill(view.stats);
  } else if (p.type === "bool") {
    fill(view.stats,
      pair(boolWords(p.name)[0], `${Math.round(all.share * 100)} % of the time`),
      pair("Readings", all.count.toLocaleString(fmt.LOCALE)));
  } else {
    fill(view.stats,
      pair("Lowest", word(all.min)),
      pair("Highest", word(all.max)),
      pair("Average", word(all.avg)),
      pair("Readings", all.count.toLocaleString(fmt.LOCALE)));
  }

  fill(view.graph, chart(series, from, to, { label: `${valueTitle()}, ${of}`, empty: `No readings in ${of}.`, step: (span.hours * 3600000) / span.points,
    xTicks: Math.max(3, Math.min(8, Math.floor(view.graph.clientWidth / 120))), yTicks: 5 }));
  const toggle = h("button", { type: "button", class: "btn btn-outline-secondary", "aria-expanded": String(tableShown), "aria-controls": "value-steps" },
    tableShown ? "Hide the numbers" : "Show the numbers");
  toggle.addEventListener("click", () => {
    tableShown = !tableShown;
    drawHistory();
  });
  const csv = h("button", { type: "button", class: "btn btn-outline-secondary", disabled: !all }, "Download as CSV");
  csv.addEventListener("click", download);
  fill(view.tools, toggle, csv);
  view.table.id = "value-steps";
  view.table.hidden = !tableShown;
  if (tableShown) {
    drawTable(of);
  }
}

function drawTable(of) {
  const pts = series ? series.points.slice().reverse() : [];
  if (pts.length === 0) {
    fill(view.table, h("p", { class: "owl-muted" }, `No readings in ${of}.`));
    return;
  }

  const isBool = p.type === "bool";
  const u = fmt.unit(p.unit);
  const head = isBool ? ["Time", boolWords(p.name)[0], "Readings"] : ["Time", `Average${u ? `, ${u}` : ""}`, "Lowest", "Highest", "Readings"];
  const rows = pts.map((x) => h("tr", null,
    h("th", { scope: "row", class: "fw-normal text-nowrap" }, fmt.full(x.at)),
    isBool
      ? h("td", { class: "owl-num" }, `${Math.round(x.avg * 100)} %`)
      : [h("td", { class: "owl-num" }, fmt.number(x.avg, p.unit)), h("td", { class: "owl-num" }, fmt.number(x.min, p.unit)),
        h("td", { class: "owl-num" }, fmt.number(x.max, p.unit))],
    h("td", { class: "owl-num" }, String(x.count))));
  fill(view.table,
    h("table", { class: "table table-sm owl-steps-table" },
      h("caption", { class: "caption-top" }, `The steps of ${of}, the newest first: each the middle of its step`),
      h("thead", null, h("tr", null, head.map((x) => h("th", { scope: "col" }, x)))),
      h("tbody", null, rows)));
}

/** The steps as a CSV file: times in UTC (ISO 8601), numbers with a point - for a spreadsheet or a program. */
function download() {
  if (!series || series.points.length === 0) {
    return;
  }

  const isBool = p.type === "bool";
  const lines = [isBool ? "time,share_on,readings" : "time,average,lowest,highest,readings"];
  for (const x of series.points) {
    const at = new Date(x.at).toISOString();
    lines.push(isBool ? `${at},${x.avg},${x.count}` : `${at},${x.avg},${x.min},${x.max},${x.count}`);
  }

  const words = `${card.thing.name}-${driver}-${name}-${span.id}`.toLowerCase().replace(/[^a-z0-9_-]+/g, "-").replace(/^-+|-+$/g, "");
  const url = URL.createObjectURL(new Blob([lines.join("\r\n") + "\r\n"], { type: "text/csv" }));
  const a = h("a", { href: url, download: `${words || "owlos-value"}.csv`, hidden: true });
  document.body.append(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10000);
  say("Downloading the CSV file.");
}

// -- live ----------------------------------------------------------------------------------------

function listen() {
  live.on("value", (e) => {
    if (e.thing !== thingId) {
      return;
    }

    card.thing.lastSeen = e.at;
    if (e.driver === driver && e.name === name) {
      p.value = e.value;
      p.reportedAt = e.at;
      drawHead();
    }
  });
  live.on("online", (e) => {
    if (e.thing === thingId) {
      card.thing.online = true;
      drawHead();
    }
  });
  live.on("offline", (e) => {
    if (e.thing === thingId) {
      card.thing.online = false;
      drawHead();
      say(`${card.thing.name} is offline.`);
    }
  });
  live.on("removed", (e) => {
    if (e.thing === thingId) {
      clearTimeout(againTimer);
      away("This controller was deleted.");
    }
  });
  live.onAgain(async () => {
    try {
      card = await api.get(`/api/things/${thingId}`);
      p = card.properties.find((x) => x.driver === driver && x.name === name) || p;
      drawHead();
      if (p.type !== "text") {
        loadSeries();
      }
    } catch {
      // the stream is back but the server is not: the next event tries again
    }
  });
  setInterval(drawHead, 15000);
}
