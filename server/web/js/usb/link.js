// One controller on one USB cable: the lines of firmware/main/console.c over Web Serial. From OWLOS Flight
// Radar's site/link.js (the skills' esp32-flash-and-settings, usb-console), its planes taken out.
//   page   OWLOS HELLO                 board  OWLOS READY owlos <version> <chip> <mac>
//   page   OWLOS SET {...}             board  OWLOS OK, or OWLOS ERR <why>
//   page   OWLOS GET                   board  OWLOS CFG {...}

const within = (promise, ms) => Promise.race([promise, new Promise((r) => {
  setTimeout(r, ms);
})]);

/* the link on each port: a port left open by a try that failed must be let go, or it stays busy */
const links = new WeakMap();

/* what a serial line can say and still go on: the read breaks, a new reader carries on. A board
 * restarting is full of them, a CP210x reports them, a CH340 hardly ever */
const LINE_ERRORS = ["BreakError", "BufferOverrunError", "FramingError", "ParityError"];

/* a write the cable has not taken in this long is dropped: a USB chip that stopped answering would
 * otherwise hold the port's writer for ever, and a port with a writer on it can never close again */
const WRITE_MS = 2000;

export class Link {
  constructor(port) {
    this.port = port;
    this.encoder = new TextEncoder();
    this.lines = [];
    this.writing = Promise.resolve();
    this.onLine = null;                                // every line, the board's log too
    this.onSent = null;                                // every line the page sends, as it may be shown
    this.onLost = null;
    this.ended = false;                                // nothing more comes from the port
  }

  async open() {
    await links.get(this.port)?.close();
    links.set(this.port, this);
    try {
      await this.port.open({ baudRate: 115200, bufferSize: 65536 });
    } catch (e) {
      const why = new Error(`The port did not open (${e.message}). Another tab or program may have it - a serial monitor, ` +
        "another page of the panel. Or its USB chip stopped answering: take the cable out and put it back.");
      why.notOpened = true;
      throw why;
    }
    this.opened = true;
    // The browser opens a port with DTR and RTS both on. RTS goes off first, then DTR: on the usual
    // two-transistor circuit EN is never pulled low that way, and on the chip's own USB the line state
    // never passes through "reset". So opening does not restart the board.
    await within(this.port.setSignals({ requestToSend: false }), 1000);
    await within(this.port.setSignals({ dataTerminalReady: false }), 1000);
    this.pumping = this.pump();
  }

  async pump() {
    const decoder = new TextDecoder();
    let text = "";
    while (this.port.readable && !this.closing) {
      this.reader = this.port.readable.getReader();
      try {
        for (;;) {
          const { value, done } = await this.reader.read();
          if (done) {
            this.closing = true;
            break;
          }
          text += decoder.decode(value, { stream: true });
          let i;
          while ((i = text.indexOf("\n")) >= 0) {
            // the board's colours out, every other control sequence too, and the control letters but the tab
            const line = text.slice(0, i).replace(/\x1b\[[0-9;?]*[ -/]*[@-~]/g, "").replace(/[\x00-\x08\x0b-\x1f\x7f]/g, "");
            text = text.slice(i + 1);
            try {
              this.take(line);
            } catch (e) {
              console.warn("a line the page could not take", e);
            }
          }
          if (text.length > 16384) {                    // no line end for 16 KB: not a line of ours
            text = "";
          }
        }
      } catch (e) {
        if (LINE_ERRORS.includes(e.name)) {
          text = "";                                   // what came before the break is not the start of the next line
          this.take(`(${e.name} on the line)`);
        } else {
          console.warn("the port went away", e);
          this.closing = true;
        }
      } finally {
        this.reader.releaseLock();
      }
    }
    this.ended = true;
    this.onLost?.();
  }

  take(line) {
    // the board may glue the end of its log onto a line of ours: its words start where "OWLOS " does
    const at = line.indexOf("OWLOS ");
    if (at >= 0) {
      this.lines.push(line.slice(at));
      if (this.lines.length > 64) {
        this.lines.shift();
      }
    }
    this.onLine?.(line);
  }

  /* A newline first: bytes garbled while the board restarts would otherwise glue onto the command. One
   * at a time: the port has one writer. A write that failed fails alone, the next ones still go.
   * shown: the line as the page's log may show it, for a line with a password in it. */
  send(line, shown = line) {
    this.writing = this.writing.catch(() => {}).then(async () => {
      const writable = this.port.writable;
      if (!writable) {
        throw new Error("the port is closed");
      }
      const writer = writable.getWriter();
      this.onSent?.(shown);
      try {
        const went = await within(writer.write(this.encoder.encode(`\n${line}\n`)).then(() => true), WRITE_MS);
        if (!went) {
          await within(writer.abort().catch(() => {}), 1000);
          throw new Error(`the cable took nothing for ${WRITE_MS / 1000} s`);
        }
      } finally {
        writer.releaseLock();
      }
    });
    return this.writing;
  }

  async expect(prefix, ms) {
    const prefixes = Array.isArray(prefix) ? prefix : [prefix];
    const until = Date.now() + ms;
    while (Date.now() < until) {
      const i = this.lines.findIndex((l) => prefixes.some((p) => l.startsWith(p)));
      if (i >= 0) {
        return this.lines.splice(i, 1)[0];
      }
      await new Promise((r) => setTimeout(r, 60));
    }
    return null;
  }

  /* who is on the cable: { version, chip, mac }; null: no OWLOS firmware answers */
  async hello(tries = 8) {
    for (let t = 0; t < tries; t++) {
      await this.send("OWLOS HELLO");
      const line = await this.expect("OWLOS READY", 800);
      if (line) {
        const [, , what, version, chip, mac] = line.split(" ");
        // each in its own shape, or it is not ours: they go into the page
        // a firmware the server built says its build after a plus: 0.1.0+3fa2c1d09e8b
        const shaped = /^\d+(\.\d+)*(\+[0-9a-f]{1,16})?$/.test(version ?? "") && /^[a-z0-9]{1,16}$/.test(chip ?? "") && /^[0-9a-f]{12}$/i.test(mac ?? "");
        return what === "owlos" && shaped ? { version, chip, mac: mac.toLowerCase() } : null;
      }
    }
    return null;
  }

  /* settings, and what the board said to them: "OWLOS OK", "OWLOS ERR why", or null when nothing came in
   * time. An answer to an earlier SET that nobody waited for is not taken for this one's */
  async sendSet(json, shown, ms = 5000) {
    this.lines = this.lines.filter((l) => l !== "OWLOS OK" && !l.startsWith("OWLOS ERR"));
    await this.send(`OWLOS SET ${JSON.stringify(json)}`, shown);
    return this.expect(["OWLOS OK", "OWLOS ERR"], ms);
  }

  /* what the board says of itself (firmware/main/console.c: never a password, never its secret), or null */
  async config() {
    for (let t = 0; t < 2; t++) {
      await this.send("OWLOS GET");
      const line = await this.expect("OWLOS CFG ", 3000);
      if (!line) {
        return null;
      }
      try {
        return JSON.parse(line.slice(10));
      } catch (e) {
        console.warn("a settings line not whole", e);  // noise while the board starts: asked once more
      }
    }
    return null;
  }

  async close() {
    this.onLost = null;
    this.onLine = null;
    if (links.get(this.port) === this) {
      links.delete(this.port);
    }
    if (!this.opened) {
      return;
    }
    this.opened = false;
    await this.writing.catch(() => {});                // every write done or dropped: none holds the port
    this.closing = true;
    try {
      await within(this.reader?.cancel(), 1000);
    } catch (e) {
      console.warn(e);
    }
    await within(this.pumping, 1000);
    try {
      await within(this.port.close(), 2000);
    } catch (e) {
      console.warn(e);
    }
  }
}
