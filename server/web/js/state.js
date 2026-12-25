// A controller's state, said the same way on every page (one colour, one
// meaning, and a shape with it so it is never the colour alone):
//   online           a green dot
//   needs you        a red square: a device does not answer, the new wiring has not reached it
//   offline          a hollow grey ring
//   never connected  a dashed ring

import { h, s } from "./dom.js";
import * as fmt from "./format.js";

export function stateOf(thing) {
  if (!thing.lastSeen) {
    return { key: "never", word: "Never connected", dot: "is-never" };
  }

  if (!thing.online) {
    return { key: "offline", word: "Offline", dot: "is-offline" };
  }

  if (thing.problems.length > 0) {
    return { key: "fault", word: "Needs you", dot: "is-fault" };
  }

  return { key: "online", word: "Online", dot: "is-online" };
}

export function badge(state) {
  return h("span", { class: "owl-state" }, h("span", { class: "owl-dot " + state.dot, "aria-hidden": "true" }), state.word);
}

/** Since when it is in its state: online since the current link began, offline since it was last heard. */
export function since(thing, onlineFrom) {
  if (!thing.lastSeen) {
    return "it has not said hello yet";
  }

  if (thing.online) {
    return onlineFrom ? `for ${fmt.span((Date.now() - new Date(onlineFrom)) / 1000)}` : "now";
  }

  return `since ${fmt.moment(thing.lastSeen)}`;
}

/** The WiFi signal as four bars, with its number in words beside for a screen reader. */
export function bars(dbm) {
  const sig = fmt.signal(dbm);
  const svg = s("svg", { class: "owl-bars", viewBox: "0 0 20 16", "aria-hidden": "true", focusable: "false" },
    [0, 1, 2, 3].map((i) => s("rect", { x: i * 5.2, y: 12 - i * 4, width: 3.6, height: 4 + i * 4, rx: 0.8, class: i < sig.bars ? "is-lit" : "" })));
  return h("span", { class: "owl-signal", title: `${sig.word}, ${dbm} dBm` }, svg, h("span", { class: "visually-hidden" }, sig.word));
}

// The order of the numbers in a list: the air first, as a person reads a room.
const UNIT_ORDER = ["C", "%", "ppm", "hPa", "lx", "V"];

/**
 * The numbers a controller shows in a list: its devices' own measured values
 * (not its health), those with a unit only - a bare count says nothing out of
 * its tile - the temperature first, one of each unit (a board with two
 * thermometers shows one), at most three.
 */
export function headline(properties, most = 3) {
  const rank = (u) => (UNIT_ORDER.includes(u) ? UNIT_ORDER.indexOf(u) : UNIT_ORDER.length);
  const units = new Set();
  return properties
    .filter((p) => p.driver !== "sys" && p.access === "read" && (p.type === "float" || p.type === "int") && p.value !== "" && p.unit !== "")
    .sort((a, b) => rank(a.unit) - rank(b.unit))
    .filter((p) => {
      if (units.has(p.unit)) {
        return false;
      }

      units.add(p.unit);
      return true;
    })
    .slice(0, most);
}

/** What is wrong with a device, by its "state" value (DeviceState on the server); null when nothing is. */
export function deviceProblem(state) {
  return {
    no_answer: "It does not answer: check its wires and its power",
    bad_pins: "Its pins do not suit it",
    unknown_driver: "This firmware has no such driver: update the firmware",
    bad_size: "Its width or height is not one its panel has",
  }[state] || null;
}
