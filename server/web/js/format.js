// Words and numbers as the panel writes them (ISO 9241-110, self-descriptive):
// every value with its unit and its age, offline with since when, a reason in
// plain words. Numbers and times in the panel's own English (LOCALE).

const UNITS = { C: "°C", deg: "°", "%": "%", hPa: "hPa", lx: "lx", V: "V", dBm: "dBm", ms: "ms", B: "B", s: "s", ppm: "ppm", ppb: "ppb" };

// The panel speaks English, so its numbers, days and months do too: one
// language on the screen ("Sun 13:45", "19.1 °C"), whatever the browser's.
export const LOCALE = "en-GB";

/** A day's short name: Mon, Tue. */
export function weekday(at) {
  return new Date(at).toLocaleDateString(LOCALE, { weekday: "short" });
}

/** A unit as it is written next to a number. */
export function unit(u) {
  return UNITS[u] ?? u ?? "";
}

/** The decimals that suit a unit: a temperature to a tenth, a humidity whole. */
function decimals(u, v) {
  switch (u) {
    case "C":
      return 1;
    case "%":
    case "hPa":
    case "lx":
    case "dBm":
    case "deg":
    case "ms":
    case "ppm":
    case "ppb":
      return 0;
    case "V":
      return 2;
    default:
      return Number.isInteger(v) ? 0 : 2;
  }
}

/** A number for its unit ("21.5", "47"); a text that is not a number as it is. */
export function number(value, u) {
  const v = Number(value);
  if (value === "" || value === null || !Number.isFinite(v)) {
    return String(value ?? "");
  }

  const d = decimals(u, v);
  return v.toLocaleString(LOCALE, { minimumFractionDigits: d, maximumFractionDigits: d });
}

/** Bytes as people read them: 178 KB. */
export function bytes(n) {
  const v = Number(n);
  if (!Number.isFinite(v)) {
    return "";
  }

  if (v < 1024) {
    return `${v} B`;
  }

  if (v < 1024 * 1024) {
    return `${Math.round(v / 1024)} KB`;
  }

  return `${(v / 1024 / 1024).toLocaleString(LOCALE, { maximumFractionDigits: 1 })} MB`;
}

/** A length of time: "45 s", "12 min", "3 h 12 min", "2 days 4 h". */
export function span(seconds) {
  const s = Math.max(0, Math.round(seconds));
  if (s < 60) {
    return `${s} s`;
  }

  const m = Math.floor(s / 60);
  if (m < 60) {
    return `${m} min`;
  }

  const h = Math.floor(m / 60);
  if (h < 24) {
    return m % 60 === 0 ? `${h} h` : `${h} h ${m % 60} min`;
  }

  const d = Math.floor(h / 24);
  const days = d === 1 ? "1 day" : `${d} days`;
  return h % 24 === 0 ? days : `${days} ${h % 24} h`;
}

/** How long ago: "now", "20 s ago", "5 min ago", "3 h ago", "yesterday", "4 days ago". */
export function ago(at, now = Date.now()) {
  const s = Math.max(0, Math.round((now - new Date(at).getTime()) / 1000));
  if (s < 10) {
    return "now";
  }

  if (s < 60) {
    return `${Math.floor(s / 10) * 10} s ago`;
  }

  const m = Math.floor(s / 60);
  if (m < 60) {
    return `${m} min ago`;
  }

  const h = Math.floor(m / 60);
  if (h < 24) {
    return `${h} h ago`;
  }

  const d = Math.floor(h / 24);
  return d === 1 ? "yesterday" : `${d} days ago`;
}

/** The time of day: 15:21. */
export function clock(at) {
  return new Date(at).toLocaleTimeString(LOCALE, { hour: "2-digit", minute: "2-digit" });
}

/** A day of the year: 21 Dec. */
export function date(at) {
  return new Date(at).toLocaleDateString(LOCALE, { day: "numeric", month: "short" });
}

/** A moment told from today: "15:21", "yesterday 15:21", "Mon 15:21", "21 Dec". */
export function moment(at, now = new Date()) {
  const d = new Date(at);
  const today = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  const day = new Date(d.getFullYear(), d.getMonth(), d.getDate());
  const days = Math.round((today - day) / 86400000);
  if (days <= 0) {
    return clock(d);
  }

  if (days === 1) {
    return `yesterday ${clock(d)}`;
  }

  if (days < 7) {
    return `${d.toLocaleDateString(LOCALE, { weekday: "short" })} ${clock(d)}`;
  }

  return d.toLocaleDateString(LOCALE, { day: "numeric", month: "short" });
}

/** A date and time in full, for a title on hover and for the record. */
export function full(at) {
  return new Date(at).toLocaleString(LOCALE, { dateStyle: "medium", timeStyle: "short" });
}

const ENDS = {
  silent: "it went silent",
  bye: "it said goodbye",
  restarted: "it restarted",
  rejoined: "it joined again",
  server_stopped: "the server stopped",
  key_changed: "it was given a new key",
  dropped: "the server dropped it",
};

/** Why a link ended, in words. */
export function ended(reason) {
  return ENDS[reason] || reason || "";
}

const RESETS = {
  unknown: "for a reason it did not say",
  power_on: "its power came on",
  reset_pin: "its reset button",
  software: "it was told to",
  panic: "a crash (panic)",
  interrupt_watchdog: "a crash (interrupt watchdog)",
  task_watchdog: "a hang (task watchdog)",
  watchdog: "a hang (watchdog)",
  deep_sleep: "it woke from deep sleep",
  brownout: "a brownout: its power dipped",
  sdio: "the SDIO host",
  usb: "the USB port",
  jtag: "the debugger",
  efuse: "an eFuse fault",
  power_glitch: "a glitch of its power",
  cpu_lockup: "a CPU lockup",
};

/** Why a controller restarted, in words. */
export function reset(reason) {
  return RESETS[reason] || reason || RESETS.unknown;
}

/** The WiFi signal in words and in bars (0..4): -50 dBm is excellent, -85 hardly there. */
export function signal(dbm) {
  if (dbm === null || dbm === undefined || dbm === 0) {
    return { bars: 0, word: "no signal" };
  }

  if (dbm >= -55) {
    return { bars: 4, word: "excellent" };
  }

  if (dbm >= -67) {
    return { bars: 3, word: "good" };
  }

  if (dbm >= -75) {
    return { bars: 2, word: "fair" };
  }

  return { bars: 1, word: "weak" };
}

/** "1 device", "3 devices". */
export function count(n, one, many) {
  return n === 1 ? `1 ${one}` : `${n} ${many || one + "s"}`;
}
