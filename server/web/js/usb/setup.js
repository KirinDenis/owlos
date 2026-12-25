// "Set it up over USB" (docs/ARCHITECTURE.md 9): the panel puts the OWLOS firmware on a controller plugged
// into this computer, hands it the WiFi and its setup line over the same cable, and watches it come online.
// The WiFi's name and password go to the board only, never to the server; the page's log never shows them.
// Four steps, each saying what happens and what the person does; a step that fails says why and how on.

import { h, fill } from "../dom.js";
import { modal } from "../dialog.js";
import * as fmt from "../format.js";
import { Link } from "./link.js";
import { detect, firmwareFor, flash } from "./flasher.js";

const STEPS = ["Connect", "Firmware", "WiFi", "Online"];
const WRITE_STEPS = ["Connect", "Firmware", "Started"];
const LOG_LINES = 300;

const wait = (ms) => new Promise((r) => {
  setTimeout(r, ms);
});

/* what a board without its setup line is told: the firmware alone gives it none */
const SET_UP_FIRST = "set it up over USB first (Settings, Make a new key), then write this firmware.";

/* the board's no without its "OWLOS ERR " (firmware/main/console.c) */
const saidNo = (answer) => answer.slice("OWLOS ERR ".length);

/* An ESP32-S2 has no USB JTAG/serial, and OWLOS no console on its own USB (firmware/main/console.c): a board on
 * that port could take the firmware, but never its WiFi and its setup line - so it is not written at all. */
const NO_S2_CONSOLE = "This ESP32-S2 is on the chip's own USB port, and OWLOS on an S2 answers only on its serial pins: " +
  "it cannot be set up over this cable. Use a board with a USB-serial chip (CP210x, CH340), " +
  "or a USB-serial adapter on its pins 43 (TX) and 44 (RX).";

/* Espressif's own vendor id: the chip's own USB, not a USB-serial chip in front of it */
function onOwnUsb(port) {
  const info = port.getInfo ? port.getInfo() : {};
  return info.usbVendorId === 0x303a;
}

const WIFI_WORDS = {
  connected: "on the WiFi",
  joining: "joining the WiFi",
  wrong_password: "the WiFi refused the password",
  not_found: "no WiFi of that name is in reach",
  no_wifi: "no WiFi set",
};

/* the server's ERROR codes (docs/PROTOCOL.md 8), as the board keeps the last one */
const SERVER_SAYS = {
  1: "the server does not know this controller: was it deleted? Add it again.",
  2: "the server does not take its key: make a new key on its page and set it up again.",
  3: "the server refuses its owner's account.",
  5: "the server is busy: the board tries again in a minute.",
  6: "the server does not speak this firmware's version: put the panel's firmware on it.",
};

/**
 * The dialog. thing: the controller as the panel has it ({ id, name, chip }); line: its setup line, which
 * the page has only right after it was made. chips: the catalog's chips, to name the board's chip.
 * onPage: the dialog was opened on the controller's own page (no link to it then). build: a firmware the server
 * built for this controller ({ id, version, chip }, docs/ARCHITECTURE.md 11.4), written in place of the panel's.
 * A build is only written: the board keeps its WiFi and its setup line, and starts it.
 * signer: this server's (docs/PROTOCOL.md 12), handed to the board with its setup line, or once a build is
 * written: from then on it takes this server's firmware over the air too, and no other's.
 */
export function setUpOverUsb({ thing, line = "", chips, onPage = false, build = null, signer = "" }) {
  const writeOnly = build !== null;
  const names = writeOnly ? WRITE_STEPS : STEPS;
  const d = modal(writeOnly ? `Write firmware ${build.version} to ${thing.name}` : `Set up ${thing.name} over USB`, { size: "modal-lg" });
  const steps = h("ol", { class: "owl-setup-steps mb-3", "aria-label": "Steps" }, names.map((s) => h("li", null, s)));
  // the steps above say where the person is; a screen reader hears it from this heading, which takes the focus
  const heading = h("h3", { class: "visually-hidden", tabindex: "-1" });
  const content = h("div");
  const status = h("p", { class: "owl-small mb-0 mt-2", role: "status", "aria-live": "polite" });
  const logText = h("pre", { class: "owl-log mb-0" });
  const log = h("details", { class: "mt-3" }, h("summary", { class: "owl-small" }, "What the board said"), logText);
  fill(d.body, steps, heading, content, status, log);

  let port = null;
  let link = null;
  let mac = "";
  let busy = false;                                    // writing: the dialog stays until it is done
  let closed = false;
  let stepsShown = 0;                                  // counts the steps shown: a step's own loop goes on only while it is on show
  const logged = [];

  function say(text) {
    for (const l of String(text).split("\n")) {
      if (l.trim().length > 0) {
        logged.push(l);
      }
    }
    logged.splice(0, Math.max(0, logged.length - LOG_LINES));
    logText.textContent = logged.join("\n");
  }

  function hear(l) {
    l.onLine = (text) => say(text);
    l.onSent = (text) => say(`> ${text}`);
    l.onLost = () => {
      if (!closed && !busy) {
        tell("The cable went: put it back in, then Connect again.", true);
        step(0);
        connectStep();
      }
    };
    return l;
  }

  function step(n) {
    stepsShown++;
    [...steps.children].forEach((li, i) => {
      li.classList.toggle("is-done", i < n);
      if (i === n) {
        li.setAttribute("aria-current", "step");
      } else {
        li.removeAttribute("aria-current");
      }
    });
    heading.textContent = `Step ${n + 1} of ${names.length}: ${names[n]}`;
    heading.focus({ preventScroll: true });
  }

  function tell(text, bad = false) {
    status.textContent = text;
    status.classList.toggle("text-danger", bad);
  }

  function buttons(...list) {
    fill(d.foot, h("button", { type: "button", class: "btn btn-outline-secondary", "data-bs-dismiss": "modal" }, "Close"), ...list);
    // a pressed button that went with the old step took the focus with it: it comes back into the dialog
    if (!d.el.contains(document.activeElement)) {
      heading.focus({ preventScroll: true });
    }
  }

  function button(text, primary, onClick) {
    const b = h("button", { type: "button", class: `btn ${primary ? "btn-primary" : "btn-outline-secondary"}` }, text);
    b.addEventListener("click", onClick);
    return b;
  }

  async function letGoOfLink() {
    if (link) {
      const l = link;
      link = null;
      await l.close();
    }
  }

  /* false when the dialog was closed while a step waited: that step goes no further, and the board is let go */
  async function stillOpen() {
    if (closed) {
      await letGoOfLink();
      return false;
    }
    return true;
  }

  /* the step stops here, the board let go: the words say why, and Connect can be pressed again */
  async function stopHere(go, words) {
    await letGoOfLink();
    tell(words, true);
    go.disabled = false;
  }

  function chipTitle(id) {
    const c = chips.find((x) => x.id === id);
    return c ? c.title : id;
  }

  // -- 1. Connect: which board is on the cable, and what runs on it ------------------------------------

  function connectStep() {
    step(0);
    fill(content,
      h("p", null, `Plug ${thing.name} into this computer with a USB cable - one that carries data, not only power. ` +
        "Then press Connect and pick its port in the browser's list."),
      h("p", { class: "owl-small owl-muted mb-0" },
        "The list names the board's USB chip: CP210x, CH340, or USB JTAG/serial for a board on the chip's own USB."));
    const go = button("Connect", true, () => connect(go));
    buttons(go);
    go.focus();
  }

  async function connect(go) {
    go.disabled = true;
    tell("");
    try {
      port = await navigator.serial.requestPort();
    } catch (e) {
      go.disabled = false;
      if (e.name !== "NotFoundError") {
        tell(e.message, true);
      }
      return;
    }
    if (closed) {
      return;
    }
    await ask(go);
  }

  /* our firmware names itself; any other board answers its chip's ROM loader */
  async function ask(go) {
    tell("Asking the board who it is...");
    let who = null;
    try {
      link = hear(new Link(port));
      await link.open();
      who = await link.hello(4);
    } catch (e) {
      if (await stillOpen()) {
        await stopHere(go, e.message);
      }
      return;
    }
    if (!(await stillOpen())) {
      return;
    }
    let chip = "";
    if (who) {
      chip = who.chip;
      mac = who.mac;
      say(`OWLOS ${who.version} on an ${chip}, ${mac}`);
      if (writeOnly && !(await isThisOne(go))) {
        return;
      }
      if (!(await stillOpen())) {
        return;
      }
    } else if (writeOnly) {
      await stopHere(go, `No OWLOS on this board yet, so it has no WiFi and no setup line: ${SET_UP_FIRST}`);
      return;
    } else {
      await letGoOfLink();
      if (closed) {
        return;
      }
      tell("No OWLOS on it: asking its chip...");
      try {
        const rom = await detect(port, say);
        if (closed) {
          return;
        }
        mac = rom.mac;
        const known = chips.find((c) => !c.partner && c.title === rom.name);
        if (!known) {
          await stopHere(go, `This board is an ${rom.name}: OWLOS does not run on that chip. ` +
            `It runs on ${chips.filter((c) => !c.partner).map((c) => c.title).join(", ")}.`);
          return;
        }
        chip = known.id;
        if (chip === "esp32s2" && onOwnUsb(port)) {
          await stopHere(go, NO_S2_CONSOLE);
          return;
        }
      } catch (e) {
        if (!closed) {
          await stopHere(go, "The board did not answer. Hold its BOOT button down, press RESET (EN) once, let BOOT go, then Connect again. " +
            `(${e.message})`);
        }
        return;
      }
    }
    await firmwareStep(chip, who);
  }

  /* only the firmware goes on: the board must be the one set up as this controller, or another's screens go on it */
  async function isThisOne(go) {
    const c = await link.config();
    if (closed) {
      return false;
    }
    const mine = thing.id.replace(/-/g, "").toLowerCase();
    if (c && c.id && c.id.toLowerCase() !== mine) {
      await stopHere(go, `This board is set up as another controller, not ${thing.name}: plug in ${thing.name}'s own board.`);
      return false;
    }
    if (c && !c.setup) {
      await stopHere(go, `This board has no setup line yet: ${SET_UP_FIRST}`);
      return false;
    }
    return true;
  }

  // -- 2. Firmware: the panel's or the server's build, unless the board runs it already ------------------

  async function firmwareStep(chip, who) {
    step(1);
    const title = chipTitle(chip);
    if (build && build.chip !== chip) {
      const built = chipTitle(build.chip);
      await letGoOfLink();
      fill(content, h("p", { class: "text-danger" },
        `This firmware is for the ${built}, and this board is an ${title}: nothing is written. Build one for its own chip.`));
      buttons();
      return;
    }
    const other = !writeOnly && thing.chip && thing.chip !== chip
      ? h("p", { class: "alert alert-warning py-2" },
        `${thing.name} was added as an ${chipTitle(thing.chip)}, and this board is an ${title}. ` +
        "It gets the firmware for its own chip, and the panel takes the chip it says when it comes online: check its wiring's pins then.")
      : null;
    tell("");
    let fw = null;
    try {
      fw = build ? await firmwareFor(chip, `/api/builds/${build.id}`) : await firmwareFor(chip);
    } catch (e) {
      if (!(await stillOpen())) {
        return;
      }
      if (who && e.missing && !writeOnly) {
        fill(content, other, h("p", null, `It runs OWLOS ${who.version}. The panel has no firmware of its own for the ${title} to offer, so it keeps that.`));
        buttons(button("Go on", true, () => wifiStep()));
        return;
      }
      fill(content, other, h("p", { class: "text-danger" }, e.message),
        e.missing && !writeOnly ? h("p", { class: "owl-small owl-muted mb-0" }, `On the server's computer, firmware\\BUILD.BAT ${chip} builds it and puts it where the panel finds it.`) : null);
      buttons(button("Try again", true, () => firmwareStep(chip, who)));
      return;
    }

    if (!(await stillOpen())) {
      return;
    }
    const size = fmt.bytes(fw.bytes);
    if (writeOnly) {
      const same = who.version === fw.version;
      fill(content,
        h("p", null, same
          ? `It runs this firmware already: OWLOS ${fw.version}.`
          : `It runs OWLOS ${who.version}. Firmware ${fw.version} goes on it: ${size}, about a minute.`),
        h("p", { class: "owl-small owl-muted mb-0" }, "Its WiFi and its setup line stay: it comes online by itself once it has started."));
      buttons(button(same ? "Write it again" : `Write ${fw.version}`, true, () => write(fw, false)));
      return;
    }
    if (who) {
      const same = who.version === fw.version;
      fill(content, other,
        h("p", null, same
          ? `It runs OWLOS ${who.version}, the panel's own.`
          : `It runs OWLOS ${who.version}; the panel has ${fw.version}.`),
        h("p", { class: "owl-small owl-muted mb-0" }, "Writing it again keeps its WiFi and setup line."));
      buttons(
        button(same ? "Write it again" : `Keep ${who.version}`, false, () => (same ? write(fw, false) : wifiStep())),
        button(same ? "Go on" : `Write ${fw.version}`, true, () => (same ? wifiStep() : write(fw, false))));
      return;
    }

    const erase = h("input", { class: "form-check-input", type: "checkbox", id: "usb-erase", "aria-describedby": "usb-erase-help" });
    fill(content, other,
      h("p", null, `OWLOS ${fw.version} for the ${title} goes on it: ${size}, about a minute.`),
      h("div", { class: "form-check" },
        erase,
        h("label", { class: "form-check-label", for: "usb-erase" }, "Erase the board first"),
        h("div", { class: "form-text", id: "usb-erase-help" },
          "For a board that had other firmware on it: everything on it goes, that firmware's own settings too. " +
          "Without it, only the firmware's own parts are written.")));
    buttons(button("Write the firmware", true, () => write(fw, erase.checked)));
  }

  async function write(fw, erase) {
    if (busy || closed) {
      return;                                          // pressed twice: the first press writes; or pressed as the dialog went
    }
    busy = true;
    buttons();                                         // at once: a second press finds no button
    await letGoOfLink();
    const bar = h("div", { class: "progress-bar", style: "width: 0%" });
    const meter = h("div", { class: "progress", role: "progressbar", "aria-label": "Writing the firmware", "aria-valuemin": "0", "aria-valuemax": "100", "aria-valuenow": "0" }, bar);
    fill(content, h("p", null, `Writing OWLOS ${fw.version}: keep the cable in. The dialog stays until it is done.`), meter);
    buttons();
    tell("Starting the chip's loader...");
    let shown = -1;
    try {
      await flash(port, fw, erase, (pct) => {
        if (pct !== shown) {
          shown = pct;
          bar.style.width = `${pct}%`;
          meter.setAttribute("aria-valuenow", String(pct));
          if (pct % 10 === 0) {
            tell(`Writing: ${pct} %`);              // a screen reader hears tens, not every step
          }
        }
      }, say);
    } catch (e) {
      busy = false;
      tell(`The firmware was not written: ${e.message}`, true);
      fill(content, h("p", null, "Check the cable, then try again. A board that does not answer: hold BOOT down, press RESET once, let BOOT go."));
      buttons(button("Try again", true, () => write(fw, erase)));
      return;
    }
    tell("Written. The board starts its new firmware...");
    link = await findAgain();
    busy = false;
    if (!link) {
      tell("The board did not come back on the cable. Press its RESET (EN) button once, then Connect again.", true);
      connectStep();
      return;
    }
    if (writeOnly) {
      await startedStep(fw);
      return;
    }
    wifiStep();
  }

  // -- 3 (a build only written): it runs the firmware, with its own WiFi and setup line -------------------

  async function startedStep(fw) {
    step(2);
    // this server's signer, so the next firmware can come over the air
    let signed = null;
    if (signer) {
      try {
        signed = await link.sendSet({ signer }, "OWLOS SET (this server's signer)");
      } catch (err) {
        say(err.message);
      }
    }
    const c = await link.config();
    await letGoOfLink();
    tell(`${thing.name} runs firmware ${fw.version} now.`);
    let air = null;
    if (signer && signed === "OWLOS OK") {
      air = h("p", null, "It takes this server's firmware over the air from now on: the next one can go from its page, without the cable.");
    } else if (signer) {
      air = h("p", { class: "text-warning-emphasis" }, `It did not take this server's signer (${signed ? saidNo(signed) : "no answer"}): ` +
        "firmware goes to it over USB until it does.");
    }
    fill(content,
      h("p", null, c && c.ssid
        ? `It joins ${c.ssid} with its own setup line and comes online by itself, drawing its screens itself.`
        : "It joins its WiFi with its own setup line and comes online by itself, drawing its screens itself."),
      air,
      h("p", { class: "owl-small owl-muted mb-0" }, "The cable can come out."));
    buttons(button("Done", true, () => d.close()));
  }

  /* After a restart: the same port for a board behind a USB chip; a board on the chip's own USB comes
   * back as a new port, so every port the page may use is asked, and the board is known by its MAC */
  async function findAgain() {
    await wait(1500);
    for (let t = 0; t < 8 && !closed; t++) {
      const ports = await navigator.serial.getPorts();
      const order = [port, ...ports.filter((p) => p !== port)];
      for (const p of order) {
        const l = hear(new Link(p));
        link = l;
        try {
          await l.open();
          const who = await l.hello(3);
          if (who && who.mac === mac) {
            port = p;
            say(`OWLOS ${who.version} started, ${mac}`);
            return l;
          }
        } catch (e) {
          console.warn(e);
        }
        link = null;
        await l.close();
      }
      await wait(1500);
    }
    return null;
  }

  // -- 3. WiFi: the network's name and password, and the setup line, over the cable ---------------------

  function wifiStep() {
    step(2);
    tell("");
    const words = line.split(" ");
    const host = words[1] || "";
    const local = /^(localhost|127\.|::1$|\[::1\])/i.test(host);
    const ssid = h("input", { class: "form-control", id: "usb-ssid", maxlength: "32", required: true, autocomplete: "off", spellcheck: "false" });
    const pass = h("input", { class: "form-control", id: "usb-pass", type: "password", maxlength: "64", autocomplete: "off", "aria-describedby": "usb-pass-help" });
    const show = h("input", { class: "form-check-input", type: "checkbox", id: "usb-show" });
    show.addEventListener("change", () => {
      pass.type = show.checked ? "text" : "password";
    });
    const ssidError = h("div", { class: "invalid-feedback" }, "The WiFi's name.");
    const form = h("form", { id: "usb-wifi", novalidate: true },
      local ? h("p", { class: "alert alert-warning py-2" },
        `Its setup line names the server as ${host}: a board on the WiFi cannot reach this computer by that name. ` +
        "Boards:PublicHost in the server's settings gives the address it can (the server's README). It can still be sent.") : null,
      h("div", { class: "mb-3" },
        h("label", { class: "form-label", for: "usb-ssid" }, "WiFi network"),
        ssid, ssidError,
        h("div", { class: "form-text" }, "A 2.4 GHz network: the ESP32 does not hear 5 GHz ones.")),
      h("div", { class: "mb-2" },
        h("label", { class: "form-label", for: "usb-pass" }, "Password"),
        pass,
        h("div", { class: "form-text", id: "usb-pass-help" }, "Empty for an open network. Both go to the board over the cable, never to this server.")),
      h("div", { class: "form-check" }, show, h("label", { class: "form-check-label", for: "usb-show" }, "Show the password")));
    fill(content, form);
    // the form's own submit button, though it stands in the dialog's foot: Enter in either field sends too
    const send = h("button", { type: "submit", form: "usb-wifi", class: "btn btn-primary" }, "Send to the board");
    buttons(send);
    form.addEventListener("submit", async (e) => {
      e.preventDefault();
      ssid.classList.remove("is-invalid");
      if (ssid.value.trim().length === 0) {
        ssid.classList.add("is-invalid");
        ssid.focus();
        return;
      }
      send.disabled = true;
      tell("Sending...");
      let answer = null;
      try {
        const set = { ssid: ssid.value.trim(), pass: pass.value, line };
        if (signer) {
          set.signer = signer;
        }
        answer = await link.sendSet(set, "OWLOS SET (the WiFi and the setup line, not shown)");
      } catch (err) {
        answer = null;
        say(err.message);
      }
      send.disabled = false;
      if (answer === "OWLOS OK") {
        pass.value = "";
        onlineStep();
      } else if (answer) {
        tell(`The board said no: ${saidNo(answer)}.`, true);
      } else {
        tell("The board did not answer: is the cable still in? Send again.", true);
      }
    });
    ssid.focus();
  }

  // -- 4. Online: what the board says of itself, until the server has it ---------------------------------

  async function onlineStep() {
    step(3);
    const mine = stepsShown;                           // "Back to the WiFi" shows another step: this loop ends there
    let refused = "";                                  // the WiFi's no it shows, once: its button stays put
    const wifiLine = h("li", null, "WiFi: asking the board...");
    const serverLine = h("li", null, "Server: waiting for the WiFi");
    const hint = h("p", { class: "owl-small owl-muted mb-0" });
    fill(content, h("ul", { class: "mb-2" }, wifiLine, serverLine), hint);
    buttons();
    tell("The board joins the WiFi, then calls the server.");
    const began = Date.now();
    const udpPort = line.split(" ")[2] || "";
    while (!closed && link && mine === stepsShown) {
      const c = await link.config();
      if (closed || !link || mine !== stepsShown) {
        return;
      }
      if (c) {
        const wifiWord = WIFI_WORDS[c.wifi] || c.wifi;
        wifiLine.textContent = `WiFi: ${wifiWord}${c.wifi === "connected" && c.ip ? `, ${c.ip}` : ""}${c.ssid ? ` (${c.ssid})` : ""}`;
        const serverWord = c.stage === "online" ? "online"
          : c.stage === "wait" ? (SERVER_SAYS[c.error] || `the server said no (${c.error})`)
          : c.wifi === "connected" ? `calling ${c.server}:${c.port}` : "waiting for the WiFi";
        serverLine.textContent = `Server: ${serverWord}`;
        if (c.stage === "online") {
          tell(`${thing.name} is online.`);
          fill(hint, "Its wiring and its displays come from the panel now. The cable can come out.");
          buttons(onPage ? null : h("a", { class: "btn btn-outline-secondary", href: `/thing.html?id=${thing.id}` }, "Open its page"),
            button("Done", true, () => d.close()));
          await letGoOfLink();
          return;
        }
        if (c.wifi === "wrong_password" || c.wifi === "not_found") {
          if (refused !== c.wifi) {
            refused = c.wifi;
            tell(`The board cannot join the WiFi: ${wifiWord}.`, true);
            fill(hint, "Check the name and the password, then send them again.");
            buttons(button("Back to the WiFi", true, () => wifiStep()));
          }
        } else if (Date.now() - began > 45000 && c.wifi === "connected" && c.stage === "hello") {
          fill(hint, `It is on the WiFi, and the server does not answer it. Is UDP port ${udpPort} open in this computer's firewall, ` +
            "and is the address in its setup line one the WiFi can reach?");
        }
      }
      await wait(1500);
    }
  }

  d.el.addEventListener("hide.bs.modal", (e) => {
    if (busy) {
      e.preventDefault();                              // a write cut off leaves the board dark
      tell("Writing: the dialog stays until it is done. Keep the cable in.");
      return;
    }
    // going: a step that waits goes no further from now on, not only once the dialog has faded out
    closed = true;
  });
  d.el.addEventListener("hidden.bs.modal", async () => {
    closed = true;
    await letGoOfLink();
    window.bootstrap.Modal.getInstance(d.el)?.dispose();
    d.el.remove();
  });
  connectStep();
  d.open();
}
