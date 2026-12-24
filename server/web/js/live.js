// The live events (GET /api/live, server-sent events): a value changed, a
// controller went online or offline, a wiring was taken, a dashboard was saved,
// a build or a firmware sent over the air moved on.
// One stream per page.
// The server ends each stream after five minutes and the browser comes back by
// itself; the events of a gap are not sent again, so after one the page is
// told to read its data again (onAgain).

const KINDS = ["value", "online", "offline", "wish", "wiring", "wiring_taken", "key", "removed", "screen", "dashboard", "build", "update"];
const handlers = new Map();
const stateHandlers = [];
const againHandlers = [];
const beatHandlers = [];
let source = null;
let state = "connecting";
let lost = false;
let retry = null;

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
  if (source) {
    return;
  }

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
      retry = setTimeout(start, 15000);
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

function setState(next) {
  state = next;
  stateHandlers.forEach((f) => f(next));
}
