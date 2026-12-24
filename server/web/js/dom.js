// Building the page's elements. Every text from the server or a person goes
// in as text (textContent), never as HTML: a controller's name cannot become
// a script.

/** h("a", { href: "/", class: "x" }, "text", child, ...) - an element. Attributes on*: listeners; null/false: left out. */
export function h(tag, attrs, ...children) {
  const el = document.createElement(tag);
  setAttrs(el, attrs);
  append(el, children);
  return el;
}

const SVG = "http://www.w3.org/2000/svg";

/** The same for SVG: s("rect", { x: 0, ... }). */
export function s(tag, attrs, ...children) {
  const el = document.createElementNS(SVG, tag);
  setAttrs(el, attrs);
  append(el, children);
  return el;
}

function setAttrs(el, attrs) {
  if (!attrs) {
    return;
  }

  for (const [key, value] of Object.entries(attrs)) {
    if (value === null || value === undefined || value === false) {
      continue;
    }

    if (key.startsWith("on") && typeof value === "function") {
      el.addEventListener(key.slice(2), value);
    } else if (value === true) {
      el.setAttribute(key, "");
    } else {
      el.setAttribute(key, String(value));
    }
  }
}

/** Children: elements, strings (as text), numbers, arrays of them; null and false are skipped. */
export function append(el, children) {
  for (const c of children.flat(Infinity)) {
    if (c === null || c === undefined || c === false) {
      continue;
    }

    el.append(c instanceof Node ? c : document.createTextNode(String(c)));
  }

  return el;
}

/** The element's children replaced by these. */
export function fill(el, ...children) {
  el.replaceChildren();
  return append(el, children);
}

/** A button busy while on, not disabled: a disabled button drops the keyboard's focus. */
export function busyButton(button, on) {
  button.classList.toggle("disabled", on);
  if (on) {
    button.setAttribute("aria-disabled", "true");
  } else {
    button.removeAttribute("aria-disabled");
  }
}

export function byId(id) {
  return document.getElementById(id);
}

/** An icon of the panel's own, drawn here (no icon library): a 24 x 24 outline. */
export function icon(name) {
  const paths = ICONS[name] || ICONS.dot;
  return s("svg", { viewBox: "0 0 24 24", fill: "none", stroke: "currentColor", "stroke-width": 1.75,
    "stroke-linecap": "round", "stroke-linejoin": "round", "aria-hidden": "true", focusable: "false" },
  paths.map((d) => s("path", { d })));
}

const ICONS = {
  // a board with its pins
  board: ["M7 4h10a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2z", "M9 9h6v6H9z",
    "M2 9h3M2 15h3M19 9h3M19 15h3M9 2v2M15 2v2M9 20v2M15 20v2"],
  // tiles of a page
  dash: ["M4 4h7v9H4z", "M13 4h7v5h-7z", "M13 11h7v9h-7z", "M4 15h7v5H4z"],
  // a screen on a stand
  screen: ["M4 5h16v11H4z", "M9 20h6M12 16v4"],
  // a person
  person: ["M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8z", "M4 21c1.5-4 4.5-6 8-6s6.5 2 8 6"],
  plus: ["M12 5v14M5 12h14"],
  menu: ["M4 7h16M4 12h16M4 17h16"],
  sun: ["M12 16a4 4 0 1 0 0-8 4 4 0 0 0 0 8z", "M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4"],
  moon: ["M20 14.5A8 8 0 0 1 9.5 4a8 8 0 1 0 10.5 10.5z"],
  auto: ["M12 3a9 9 0 1 0 0 18z", "M12 3a9 9 0 0 1 0 18"],
  back: ["M15 18l-6-6 6-6"],
  // a pencil
  edit: ["M4 20h4L19 9l-4-4L4 16z", "M13.5 6.5l4 4"],
  // the four corners of a screen
  full: ["M4 9V4h5M15 4h5v5M20 15v5h-5M9 20H4v-5"],
  close: ["M6 6l12 12M18 6L6 18"],
  left: ["M19 12H5M11 6l-6 6 6 6"],
  right: ["M5 12h14M13 6l6 6-6 6"],
  up: ["M12 19V5M6 11l6-6 6 6"],
  down: ["M12 5v14M6 13l6 6 6-6"],
  copy: ["M9 9h11v11H9z", "M5 15H4V4h11v1"],
  // a USB plug on its cable
  usb: ["M9 3h6v5H9z", "M7 8h10v5a5 5 0 0 1-10 0z", "M12 18v3"],
  // a mast and its waves: over the air
  air: ["M12 9v12", "M9 21h6", "M8.8 5.8a4.5 4.5 0 0 0 0 6.4", "M15.2 5.8a4.5 4.5 0 0 1 0 6.4", "M6 3a8.5 8.5 0 0 0 0 12", "M18 3a8.5 8.5 0 0 1 0 12"],
  dot: ["M12 12h.01"],
};

/** The owl of OWLOS: two eyes that watch over the house. */
export function owl() {
  return s("svg", { viewBox: "0 0 32 32", "aria-hidden": "true", focusable: "false" },
    s("path", { d: "M6 9c0-3 2-5 4-6 1 2 3 3 6 3s5-1 6-3c2 1 4 3 4 6v10c0 6-5 10-10 10S6 25 6 19z", fill: "currentColor", opacity: "0.14" }),
    s("circle", { cx: 11.5, cy: 14, r: 4.2, fill: "none", stroke: "currentColor", "stroke-width": 2 }),
    s("circle", { cx: 20.5, cy: 14, r: 4.2, fill: "none", stroke: "currentColor", "stroke-width": 2 }),
    s("circle", { cx: 12.3, cy: 14.4, r: 1.6, fill: "currentColor" }),
    s("circle", { cx: 21.3, cy: 14.4, r: 1.6, fill: "currentColor" }),
    s("path", { d: "M14.8 20l1.2 1.6 1.2-1.6", fill: "none", stroke: "currentColor", "stroke-width": 1.6, "stroke-linejoin": "round" }));
}
