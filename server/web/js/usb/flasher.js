// What the chip's own ROM loader can tell, and writing the OWLOS firmware, with esptool-js and no dialog of
// its own. From OWLOS Flight Radar's site/flasher.js (the skills' esp32-flash-and-settings, web-flasher):
// the parts of firmware/BUILD.BAT's manifest at their own addresses, the chip's MD5 of each checked.

import { ESPLoader, Transport } from "../../lib/esptool/esptool.js";
import { md5 } from "./md5.js";

/* a port that does not let go must not hold the page for ever */
const within = (promise, ms) => Promise.race([promise, new Promise((r) => {
  setTimeout(() => r(false), ms);
})]);

const wait = (ms) => new Promise((r) => {
  setTimeout(r, ms);
});

/* The reset itself, as esptool does it: DTR down first, so the BOOT pin is up when the chip wakes. With
 * it still down the chip wakes in its bootloader and nothing answers. The library's own after() asks the
 * chip about its USB first, and on the C3 no answer came */
async function restart(transport) {
  await transport.setDTR(false);
  await transport.setRTS(true);
  await wait(200);
  await transport.setRTS(false);
  await wait(100);
}

async function letGo(port, transport) {
  await within(transport.disconnect().catch((e) => console.warn(e)), 3000);
  if (port.readable) {
    await within(port.close().catch((e) => console.warn(e)), 2000);
  }
}

function terminal(say) {
  return {
    clean() {
    },
    writeLine(text) {
      say(text);
    },
    write(text) {
      say(text);
    },
  };
}

async function loader(port, say) {
  const transport = new Transport(port, false);
  const esp = new ESPLoader({ transport, baudrate: 460800, romBaudrate: 115200, terminal: terminal(say) });
  try {
    await esp.main();
  } catch (e) {
    // the tries left the chip in its bootloader: its own firmware again, and the port let go
    await within(restart(transport).catch((x) => console.warn(x)), 2000);
    await letGo(port, transport);
    throw e;
  }
  return { transport, esp };
}

/* the chip behind a port with no OWLOS on it: { name, mac }, name as esptool says it ("ESP32-S3") */
export async function detect(port, say) {
  const { transport, esp } = await loader(port, say);
  try {
    const name = esp.chip.CHIP_NAME;
    const mac = (await esp.chip.readMac(esp)).replaceAll(":", "").toLowerCase();
    await restart(transport);
    return { name, mac };
  } finally {
    await letGo(port, transport);
  }
}

/* The panel's firmware for a chip (firmware/BUILD.BAT puts it in /firmware/<chip>/), or the one in the folder
 * from names - a build of the server's, /api/builds/<id> (docs/ARCHITECTURE.md 11.4): { version, family,
 * fileArray, bytes }. Every part is fetched before anything is written: a missing one touches nothing.
 * missing: true when there is no such firmware. */
export async function firmwareFor(chip, from = "") {
  const dir = from || `/firmware/${encodeURIComponent(chip)}`;
  const got = await fetch(`${dir}/manifest.json`, { cache: "no-cache" });
  if (!got.ok) {
    const why = new Error(got.status === 404
      ? (from ? "The server has no such firmware: build it again." : `The panel has no firmware for the ${chip} yet.`)
      : `The panel answered ${got.status} for the firmware.`);
    why.missing = got.status === 404;
    throw why;
  }
  const manifest = await got.json();
  const build = manifest.builds[0];
  const fileArray = await Promise.all(build.parts.map(async (p) => {
    const answer = await fetch(`${dir}/${encodeURIComponent(p.path)}`, { cache: "no-cache" });
    if (!answer.ok) {
      throw new Error(`${p.path}: the panel answered ${answer.status}`);
    }
    return { data: new Uint8Array(await answer.arrayBuffer()), address: p.offset };
  }));
  return {
    version: manifest.version,
    family: build.chipFamily,
    fileArray,
    bytes: fileArray.reduce((sum, f) => sum + f.data.length, 0),
  };
}

/* Writes the firmware and restarts the board into it. erase: the whole flash first, for a board that had
 * other firmware on it; without it the board's own settings stay. progress(0..100) */
export async function flash(port, firmware, erase, progress, say) {
  const { fileArray, family, bytes } = firmware;
  const { transport, esp } = await loader(port, say);
  try {
    // the build must be for the chip on the cable: an S3 build in an ESP32 writes fine, matches its MD5 and stays dark
    const chip = esp.chip.CHIP_NAME;
    if (family && chip !== family) {
      await restart(transport);
      throw new Error(`This firmware is for an ${family}, the board on this cable is an ${chip}: nothing was written.`);
    }
    await esp.writeFlash({
      fileArray,
      flashMode: "keep",
      flashFreq: "keep",
      flashSize: "keep",
      eraseAll: erase,
      compress: true,
      calculateMD5Hash: md5,                           // the chip's hash of what it wrote must match
      reportProgress(index, written, size) {
        const done = fileArray.slice(0, index).reduce((sum, f) => sum + f.data.length, 0);
        const now = done + (written / size) * fileArray[index].data.length;
        progress(Math.min(99, Math.round(now / bytes * 100)));
      },
    });
    progress(100);
    await restart(transport);
  } finally {
    await letGo(port, transport);
  }
}
