// The live events (GET /api/live, server-sent events): a value changed, a
// controller went online or offline, a wiring was taken, a dashboard was saved,
// a build or a firmware sent over the air moved on.
// One stream per page, while the page is seen: a page hidden for a minute
// (another tab, a window put away) lets its stream go and takes it again once
// it is seen. So pages put away hold no connection - over plain http a browser
// has six for a server, and the server keeps eight streams a person.
// The server ends each stream after five minutes and the browser comes back by
// itself; the events of a gap, or of the time a page was put away, are not
// sent again, so after one the page is told to read its data again (onAgain).

const KINDS = ["value", "online", "offline", "wish", "wiring", "wiring_taken", "key", "removed", "screen", "dashboard", "build", "update"];
const AWAY_MS = 60000;
const handlers = new Map();
const stateHandlers = [];
const againHandlers = [];
const beatHandlers = [];
let source = null;
let state = "connecting";
let lost = false;
let retry = null;
let wanted = false;   // the page asked for the stream (start)
let away = null;      // hidden: the timer that lets the stream go

/** A handler for one kind of event; it gets { kind, thing, driver, name, value, at }. */
export function on(kind, fn) {
  if (!handlers.has(kind)) {
    handlers.set(kind, []);
  }

  handlers.get(kind).push(fn);
}

/** The stream's state for the page to show: connecting, live, lost (coming back), closed (refused). */
export function onState(fn) {
  stateHandlers.push(fn);
  fn(state);
}

/** After a gap in the stream: read what the page shows again. */
export function onAgain(fn) {
  againHandlers.push(fn);
}

/** Each event as it comes (the page's live dot beats). */
export function onBeat(fn) {
  beatHandlers.push(fn);
}

export function start() {
  wanted = true;
  open();
}

function open() {
  if (source || !wanted) {
    return;
  }

  if (document.visibilityState === "hidden") {
    lost = true;            // it opens once the page is seen, and what came meanwhile is read again then
    return;
  }

  clearTimeout(retry);
  retry = null;
  source = new EventSource("/api/live");
  source.addEventListener("open", () => {
    const again = lost;
    lost = false;
    setState("live");
    if (again) {
      againHandlers.forEach((f) => f());
    }
  });
  source.addEventListener("error", () => {
    lost = true;
    if (source.readyState === EventSource.CLOSED) {
      // Refused (signed out, or too many pages of this person open): try again in a while, not at once.
      setState("closed");
      source = null;
      clearTimeout(retry);
      retry = setTimeout(open, 15000);
    } else {
      setState("lost");
    }
  });
  for (const kind of KINDS) {
    source.addEventListener(kind, (e) => {
      let data;
      try {
        data = JSON.parse(e.data);
      } catch {
        return;
      }

      beatHandlers.forEach((f) => f(data));
      (handlers.get(kind) || []).forEach((f) => f(data));
    });
  }
}

/** Hidden for a minute: the stream goes, and the page reads its data again once it is seen. */
function letGo() {
  away = null;
  if (!source) {
    return;
  }

  source.close();
  source = null;
  lost = true;
  setState("connecting");
}

document.addEventListener("visibilitychange", () => {
  clearTimeout(away);
  away = null;
  if (document.visibilityState === "hidden") {
    away = setTimeout(letGo, AWAY_MS);
  } else {
    open();
  }
});

function setState(next) {
  state = next;
  stateHandlers.forEach((f) => f(next));
}
