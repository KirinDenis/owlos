// Whether this browser can reach a USB cable (Web Serial): the pages ask it before they offer
// "Set it up over USB", and load usb/setup.js - with esptool-js, 300 KB - only when it is pressed.

/** Web Serial is there: Chrome or Edge on a computer, the panel on https or on this computer. */
export function usbWorks() {
  return typeof navigator !== "undefined" && "serial" in navigator && window.isSecureContext;
}

/** Where a browser without Web Serial stands: a line for the page. */
export const USB_NEEDS = "Chrome or Edge on a computer can set it up over its USB cable, with the panel on https or on this computer.";
