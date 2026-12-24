// Dialogs on Bootstrap's modal: one of the page's own (a form inside it, when
// asked), and a question with its answer as a button (ask). Bootstrap keeps
// the focus inside while it is open; it gives it back only to a button made
// with data-bs-toggle, and these open from code, so modal() gives it back.

import { h, fill, icon } from "./dom.js";

// Bootstrap's own objects (its bundle is a classic script on every page).
const bootstrap = () => window.bootstrap;

let made = 0;

/** A dialog: its title, its body and its footer to fill; with form, both inside a form. */
export function modal(titleText, { form = false, size = "" } = {}) {
  const id = `dialog-${++made}`;
  const titleEl = h("h2", { class: "modal-title h5", id: `${id}-title` }, titleText);
  const body = h("div", { class: "modal-body" });
  const foot = h("div", { class: "modal-footer" });
  const formEl = form ? h("form", { novalidate: true }, body, foot) : null;
  const el = h("div", { class: "modal fade", id, tabindex: "-1", "aria-labelledby": `${id}-title`, "aria-hidden": "true" },
    h("div", { class: `modal-dialog modal-dialog-centered modal-dialog-scrollable ${size}`.trim() },
      h("div", { class: "modal-content" },
        h("div", { class: "modal-header" },
          titleEl,
          h("button", { type: "button", class: "btn-close", "data-bs-dismiss": "modal", "aria-label": "Close" })),
        formEl || [body, foot])));
  document.body.append(el);
  const instance = () => bootstrap().Modal.getOrCreateInstance(el);
  // the focus goes back to what had it: to the page's main part when that went with the page's changes
  let opener = null;
  el.addEventListener("hidden.bs.modal", () => {
    const back = opener && opener.isConnected ? opener : document.getElementById("main");
    back?.focus();
  });
  return {
    el,
    titleEl,
    body,
    foot,
    form: formEl,
    open: () => {
      opener = document.activeElement;
      instance().show();
    },
    close: () => instance().hide(),
  };
}

/**
 * A question: resolves true when the person answers with the button. The
 * focus starts on Cancel when the answer cannot be taken back (danger).
 */
export function ask(titleText, text, yesWord, { danger = false } = {}) {
  return new Promise((resolve) => {
    const d = modal(titleText);
    let yes = false;
    const no = h("button", { type: "button", class: "btn btn-outline-secondary", "data-bs-dismiss": "modal" }, "Cancel");
    const go = h("button", { type: "button", class: `btn ${danger ? "btn-danger" : "btn-primary"}` }, yesWord);
    go.addEventListener("click", () => {
      yes = true;
      d.close();
    });
    fill(d.body, h("p", { class: "mb-0" }, text));
    fill(d.foot, no, go);
    d.el.addEventListener("shown.bs.modal", () => (danger ? no : go).focus());
    d.el.addEventListener("hidden.bs.modal", () => {
      bootstrap().Modal.getInstance(d.el)?.dispose();
      d.el.remove();
      resolve(yes);
    });
    d.open();
  });
}

/** The setup line, shown this once, with Copy: after a new key. usb: sets it up over the cable instead, after this dialog has gone. */
export function showLine(titleText, lead, line, { usb = null } = {}) {
  const d = modal(titleText);
  const copy = h("button", { type: "button", class: "btn btn-outline-secondary btn-sm" }, "Copy");
  copy.addEventListener("click", async () => {
    try {
      await navigator.clipboard.writeText(line);
      copy.textContent = "Copied";
    } catch {
      copy.textContent = "Select it and copy";
    }
  });
  fill(d.body,
    h("p", null, lead),
    h("p", { class: "owl-secret p-2 border rounded bg-body-tertiary" }, line),
    h("p", { class: "mb-0" }, copy));
  let viaUsb = false;
  const usbButton = usb ? h("button", { type: "button", class: "btn btn-primary" }, icon("usb"), " Set it up over USB") : null;
  usbButton?.addEventListener("click", () => {
    viaUsb = true;
    d.close();
  });
  fill(d.foot, usbButton, h("button", { type: "button", class: usb ? "btn btn-outline-secondary" : "btn btn-primary", "data-bs-dismiss": "modal" }, "Done"));
  d.el.addEventListener("hidden.bs.modal", () => {
    bootstrap().Modal.getInstance(d.el)?.dispose();
    d.el.remove();
    if (viaUsb) {
      usb();                                           // one dialog at a time: the USB one opens once this one has gone
    }
  });
  d.open();
}
