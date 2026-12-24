// a test only, never on the site: boards behind a pretend navigator.serial, speaking the console's lines.
// assemble.sh --test puts it in _public/test.html
(() => {
  const BOARDS = [
    { mac: 'aa0000000002', build: 'ili9341', theme: 2 },
    { mac: 'aa0000000001', build: 'st7796', theme: 0 },
    { mac: 'aa0000000003', build: 'gc9a01', theme: 1 },
    { mac: 'aa0000000004', build: 'ili9486', theme: 0 },
  ];
  class FakePort extends EventTarget {
    constructor(b) {
      super();
      this.b = b;
      this.text = '';
      this.connected = true;
    }

    getInfo() {
      return { usbVendorId: 0x1a86 };
    }

    async open() {
      if (this.readable) {
        throw new DOMException('The port is already open.', 'InvalidStateError');
      }
      this.opens = (this.opens ?? 0) + 1;               // a test counts them: one try, one open
      this.fresh();
      this.writable = new WritableStream({
        // stuck: a USB chip that takes nothing, its writes end only when aborted
        write: (chunk, c) => (this.b.stuck ? new Promise((resolve, reject) => {
          c.signal.addEventListener('abort', () => reject(c.signal.reason));
        }) : this.heard(new TextDecoder().decode(chunk))),
      });
      if (this.b.build === 'ili9486') {                // a CP210x says so when a board restarts: the read breaks
        setTimeout(() => this.noise(), 30);
      }
    }

    fresh() {
      this.readable = new ReadableStream({
        start: (c) => {
          this.out = c;
        },
      });
    }

    noise() {
      const broken = this.out;
      this.fresh();
      broken?.error(new DOMException('A framing error', 'FramingError'));
    }

    async setSignals() {
    }

    /* the cable out, and in again: a NetworkError for the reader, and here no connect event */
    unplug() {
      this.connected = false;
      clearInterval(this.sky);
      const broken = this.out;
      this.out = null;
      this.readable = null;
      this.writable = null;
      broken?.error(new DOMException('The device has been lost.', 'NetworkError'));
    }

    plug() {
      this.connected = true;
    }

    async close() {
      if (this.readable?.locked || this.writable?.locked) {   // as the browser's: a stream in use keeps the port open
        throw new TypeError('Cannot close: a stream is locked');
      }
      clearInterval(this.sky);
      this.out = null;
      this.readable = null;
      this.writable = null;
    }

    line(text) {
      this.out?.enqueue(new TextEncoder().encode(`${text}\r\n`));
    }

    /* a board with the desk (a test's: fakePorts[0].b.desk = true): the app it is on (b.app, DESK at first), its
     * servers' lines, and on SHIPS two ships, as main.c say_net and sea_out write them */
    deskSay(tellApp = true) {
      if (!this.b.desk) {
        return;
      }
      if (tellApp) {
        this.line(`OWLOS APP ${this.b.app ?? 'DESK'}`);
      }
      // the WiFi on, -58 dBm, the bytes; then each server: http, ms, asked and answered how long ago (-1 never)
      this.line('OWLOS NET 1 1 0 -58 734512 61230 200 420 3100 2700 0 0 -1 -1 200 610 64000 63400 200 380 120000 119600 200 250 9000 8800 200 900 21000 20100');
      if (this.b.app === 'SHIPS') {
        const ship = (k, name, sog, cog) => `OWLOS SHIP {"type":"Feature","geometry":{"type":"Point","coordinates":[${(4.48 + k * 0.05).toFixed(5)},${(50.9 - k * 0.04).toFixed(5)}]},`
          + `"properties":{"mmsi":25700010${k},"kind":"vessel","type":70,"source":"station","name":"${name}","nav_status":0,"sog":${sog},"cog":${cog},"heading":${cog},"length":120,"beam":18}}`;
        this.line('OWLOS SEA BEGIN 0 50.9000 4.4800');
        this.line(ship(1, 'TEST OWL', 12.5, 45));
        this.line(ship(2, 'NIGHT HERON', 8, 200));
        this.line('OWLOS SEA END 2');
      }
    }

    /* mute: a cable that carries nothing back, as a CH340 sometimes does until it is plugged in again */
    heard(text) {
      if (this.b.mute) {
        return;
      }
      this.text += text;
      let i;
      while ((i = this.text.indexOf('\n')) >= 0) {
        const l = this.text.slice(0, i).trim();
        this.text = this.text.slice(i + 1);
        if (l === 'OWLOS HELLO') {
          this.line(`OWLOS READY flight-radar ${this.b.version ?? '0.8'} ${this.b.build} ${this.b.mac}`);
        } else if (l === 'OWLOS GET') {
          this.line(`OWLOS CFG ${JSON.stringify({
            ssid: 'test-net', nets: ['test-net'], lat: 50.9, lon: 4.48, place: 'Testville Sčín', country: 'XX', up: 0, theme: this.b.theme, look: 0, map: 1, ground: 1, range: 50, dist_unit: 0,
            alt_unit: 0, labels: 1, vectors: 0, beam_step: 0, clock: 0, block: 0, autopilot: 0, lost: 0, conflict: 0, fl_lo: 0, fl_hi: 0, version: this.b.version ?? '0.8', screen: this.b.screen ?? 1, flip: this.b.flip ?? 0,
            ...this.b.cfg,                             // a test's own: fakePorts[1].b.cfg = { ships_home: 1 }
          })}`);
        } else if (l === 'OWLOS SKIP') {
          this.line('OWLOS ALIGN 0');
        } else if (l === 'OWLOS SKY ON') {
          clearInterval(this.sky);
          this.line(`OWLOS ALIGN ${this.b.build === 'gc9a01' ? 1 : 0}`);
          const answer = () => {
            this.line('OWLOS SKY BEGIN TEST');
            for (let k = 0; k < 3; k++) {
              this.line(`OWLOS PLANE {"hex":"abc00${k}","flight":"TST${k}","lat":${50.9 + k * 0.1},"lon":${4.48 + k * 0.1},"alt_baro":${20000 + k * 5000},"gs":400,"track":${k * 90}}`);
            }
            this.line('OWLOS SKY END 3');
          };
          answer();
          this.sky = setInterval(answer, 15000);
          this.deskSay();
        } else if (l.startsWith('OWLOS APP ') && this.b.desk) {   // the twin opened one: here too, and said
          this.b.app = l.slice(10);
          (this.b.apps ??= []).push(this.b.app);
          this.deskSay(false);                         // not said back: the board knows the page asked
        } else if (l.startsWith('OWLOS SET ')) {
          let set;
          try {
            set = JSON.parse(l.slice(10));
          } catch (e) {
            this.line('OWLOS ERR the settings came cut short, send them again');   // as a board now says it
            continue;
          }
          if ((set.lat !== undefined && !(Math.abs(set.lat) <= 90)) || (set.lon !== undefined && !(Math.abs(set.lon) <= 180))) {
            this.line('OWLOS ERR home is not on Earth');   // and nothing of it is kept
            continue;
          }
          if (set.screen !== undefined) {
            this.b.screen = set.screen;
          }
          if (set.flip !== undefined) {
            this.b.flip = set.flip;
          }
          if (set.touch) {                             // TOUCH: the crosses, as a board says it; nothing kept
            delete set.touch;
            this.line('OWLOS ALIGN 1');
          }
          if (set.ships_home || set.ships_lat !== undefined) {   // round home, or a point: the board says one or the other
            this.b.cfg = set;
          } else {                                       // any other setting: kept, and said back on the next GET
            this.b.cfg = { ...(this.b.cfg ?? {}), ...set };
          }
          this.line('OWLOS OK');
        }
      }
    }
  }
  const ports = BOARDS.map((b) => new FakePort(b));
  // test.html?allow=0,1: the ports this browser was allowed before, given back at the start as getPorts does
  for (const i of (new URLSearchParams(location.search).get('allow') ?? '').split(',').filter(Boolean)) {
    ports[Number(i)].allowed = true;
  }
  let given = 0;
  const fake = new EventTarget();
  fake.requestPort = async () => {
    const port = ports[given++ % ports.length];
    port.allowed = true;
    return port;
  };
  fake.getPorts = async () => ports.filter((p) => p.allowed && p.connected);
  Object.defineProperty(navigator, 'serial', { value: fake, configurable: true });
  window.fakePorts = ports;                            // a test reaches its boards: fakePorts[0].b.mute = true
  window.fakeNext = (i) => {                            // and picks the port the next list gives
    given = i;
  };
  /* the cable out, or in again: the browser's disconnect and connect events, their target the port */
  const tell = (name, port) => {
    const e = new Event(name);
    Object.defineProperty(e, 'target', { value: port });
    fake.dispatchEvent(e);
  };
  window.fakeUnplug = (i) => {
    ports[i].unplug();
    tell('disconnect', ports[i]);
  };
  window.fakePlug = (i) => {
    ports[i].plug();
    tell('connect', ports[i]);
  };
})();
