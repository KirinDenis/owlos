// The frame of every signed-in page: the sidebar (Bootstrap's offcanvas on a
// narrow screen) with the person's dashboards in it, the bar above with the
// page's name, the live state, the theme and the person. A page calls shell()
// first; it answers who is signed in, or sends the browser to the sign-in page.

import { h, icon, owl, byId, fill } from "./dom.js";
import { api } from "./api.js";
import * as live from "./live.js";
import { modal } from "./dialog.js";

// Only the pages that exist: a link that leads nowhere is not offered.
const CONTROLLERS = { id: "controllers", href: "/", title: "Controllers", icon: "board" };
const DISPLAYS = { id: "displays", href: "/displays.html", title: "Displays", icon: "screen" };
const ACCOUNT = { id: "account", href: "/account.html", title: "Account", icon: "person" };

const THEMES = ["auto", "light", "dark"];
const THEME_WORDS = { auto: "as the system", light: "light", dark: "dark" };

// The side bar's state: which page, which dashboard is open, the person's dashboards.
const sideState = { page: "", dashboard: null, dashboards: [] };

/** The frame; dashboard: the id of the dashboard this page shows, if it is one. */
export async function shell(page, title, { dashboard = null } = {}) {
  const me = await api.get("/api/me");
  document.title = `${title} · OWLOS`;
  sideState.page = page;
  sideState.dashboard = dashboard;
  sideState.dashboards = await api.get("/api/dashboards").catch(() => []);
  side();
  top(title, me);
  // A dashboard saved or deleted on another page (or another device) shows here at once.
  live.on("dashboard", async () => {
    sideState.dashboards = await api.get("/api/dashboards").catch(() => sideState.dashboards);
    side();
  });
  live.start();
  return me;
}

/** The person's dashboards as the side bar has them, by name. */
export function dashboards() {
  return sideState.dashboards;
}

/** The page's name, once the page knows it (a controller's name): in the bar and the browser's tab. */
export function title(text) {
  const el = byId("page-title");
  if (el) {
    el.textContent = text;
  }

  document.title = `${text} · OWLOS`;
}

/** Said to a screen reader, politely (the page's live region). */
export function say(text) {
  const el = byId("say");
  if (el) {
    el.textContent = "";
    setTimeout(() => {
      el.textContent = text;
    }, 50);
  }
}

function pageLink(p, extra = "") {
  const here = p.id === sideState.page;
  return h("li", { class: `nav-item ${extra}`.trim() },
    h("a", { class: "nav-link" + (here ? " active" : ""), href: p.href, "aria-current": here ? "page" : null }, icon(p.icon), p.title));
}

function side() {
  const nav = byId("side");
  const focused = nav.contains(document.activeElement) ? document.activeElement.getAttribute("href") : null;
  const boards = sideState.dashboards.map((d) => {
    const here = d.id === sideState.dashboard;
    return h("li", { class: "nav-item" },
      h("a", { class: "nav-link" + (here ? " active" : ""), href: `/dashboard.html?id=${d.id}`, "aria-current": here ? "page" : null },
        icon("dash"), h("span", { class: "text-truncate" }, d.name)));
  });
  const add = h("button", { type: "button", class: "nav-link owl-nav-add" }, icon("plus"), "New dashboard");
  add.addEventListener("click", newDashboard);
  const links = [
    pageLink(CONTROLLERS),
    pageLink(DISPLAYS),
    h("li", { class: "nav-item" },
      h("div", { class: "owl-nav-head", id: "side-dashboards" }, "Dashboards"),
      h("ul", { class: "nav flex-column", "aria-labelledby": "side-dashboards" }, boards, h("li", { class: "nav-item" }, add))),
    // The person's own at the foot of the bar, apart from what they look at.
    pageLink(ACCOUNT, "owl-nav-end"),
  ];
  fill(nav,
    h("div", { class: "offcanvas-header d-lg-none justify-content-end" },
      h("button", { type: "button", class: "btn-close", "data-bs-dismiss": "offcanvas", "data-bs-target": "#side", "aria-label": "Close the menu" })),
    h("div", { class: "offcanvas-body owl-side-in" },
      h("a", { class: "owl-brand", href: "/" }, owl(), "OWLOS"),
      h("ul", { class: "nav flex-column owl-nav" }, links)));
  // Drawn again while the person was on it (a dashboard saved elsewhere): the focus stays where it was.
  if (focused) {
    const again = [...nav.querySelectorAll("a[href]")].find((x) => x.getAttribute("href") === focused);
    if (again) {
      again.focus();
    }
  }
}

/** "New dashboard": its name, then the new, empty dashboard opens to be filled. */
function newDashboard() {
  const dlg = modal("A new dashboard", { form: true });
  const input = h("input", { class: "form-control", id: "new-dashboard-name", maxlength: 40, autocomplete: "off", required: true });
  const error = h("div", { class: "invalid-feedback", id: "new-dashboard-error" });
  input.setAttribute("aria-describedby", "new-dashboard-help new-dashboard-error");
  const go = h("button", { type: "submit", class: "btn btn-primary" }, "Make it");
  fill(dlg.body,
    h("label", { class: "form-label", for: "new-dashboard-name" }, "Name"),
    input,
    h("div", { class: "form-text", id: "new-dashboard-help" }, "What it shows, or where it hangs: Hall, Greenhouse wall."),
    error);
  fill(dlg.foot, h("button", { type: "button", class: "btn btn-outline-secondary", "data-bs-dismiss": "modal" }, "Cancel"), go);
  dlg.form.addEventListener("submit", async (e) => {
    e.preventDefault();
    input.classList.remove("is-invalid");
    if (input.value.trim() === "") {
      input.classList.add("is-invalid");
      fill(error, "Give it a name.");
      input.focus();
      return;
    }

    go.disabled = true;
    try {
      const d = await api.post("/api/dashboards", { name: input.value.trim() });
      location.assign(`/dashboard.html?id=${d.id}&edit=1`);
    } catch (err) {
      input.classList.add("is-invalid");
      fill(error, err.message);
      go.disabled = false;
      input.focus();
    }
  });
  dlg.el.addEventListener("shown.bs.modal", () => input.focus());
  dlg.open();
}

function top(title, me) {
  const bar = byId("top");
  const liveDot = h("span", { class: "owl-dot is-offline", "aria-hidden": "true" });
  const liveWord = h("span", null, "Connecting");
  const liveBox = h("span", { class: "owl-live", title: "Changes reach this page as they happen" }, liveDot, liveWord);
  live.onState((state) => {
    liveDot.className = "owl-dot " + (state === "live" ? "is-live" : "is-offline");
    liveWord.textContent = { connecting: "Connecting", live: "Live", lost: "Reconnecting", closed: "Not live" }[state] || state;
  });
  live.onBeat(() => {
    liveDot.classList.remove("is-beat");
    void liveDot.offsetWidth;
    liveDot.classList.add("is-beat");
  });

  const themeButton = h("button", { type: "button", class: "btn btn-sm btn-outline-secondary owl-icon-btn" });
  const showTheme = () => {
    const mode = savedTheme();
    themeButton.replaceChildren(icon(mode === "auto" ? "auto" : mode === "dark" ? "moon" : "sun"));
    const words = `Theme: ${THEME_WORDS[mode]}. Change it`;
    themeButton.setAttribute("aria-label", words);
    themeButton.title = words;
  };
  themeButton.addEventListener("click", () => {
    const next = THEMES[(THEMES.indexOf(savedTheme()) + 1) % THEMES.length];
    try {
      if (next === "auto") {
        localStorage.removeItem("owl-theme");
      } else {
        localStorage.setItem("owl-theme", next);
      }
    } catch {
      // a browser that keeps nothing: the theme holds for this page only
    }

    applyTheme(next);
    showTheme();
  });
  window.matchMedia("(prefers-color-scheme: dark)").addEventListener("change", () => {
    if (savedTheme() === "auto") {
      applyTheme("auto");
    }
  });
  showTheme();

  const signOut = h("button", { type: "button", class: "dropdown-item" }, "Sign out");
  signOut.addEventListener("click", async () => {
    try {
      await api.post("/api/auth/logout");
    } finally {
      location.assign("/account.html");
    }
  });

  fill(bar,
    h("button", { type: "button", class: "btn btn-sm btn-outline-secondary d-lg-none owl-icon-btn", "data-bs-toggle": "offcanvas",
      "data-bs-target": "#side", "aria-controls": "side", "aria-label": "Open the menu" }, icon("menu")),
    h("h1", { id: "page-title" }, title),
    h("div", { class: "ms-auto d-flex align-items-center gap-3" },
      liveBox,
      themeButton,
      h("div", { class: "dropdown" },
        h("button", { type: "button", class: "btn btn-sm btn-outline-secondary dropdown-toggle", "data-bs-toggle": "dropdown", "aria-expanded": "false" },
          me.name || "Me"),
        h("ul", { class: "dropdown-menu dropdown-menu-end" },
          h("li", null, h("a", { class: "dropdown-item", href: "/account.html" }, "Account")),
          h("li", null, h("hr", { class: "dropdown-divider" })),
          h("li", null, signOut)))));
}

function savedTheme() {
  try {
    return localStorage.getItem("owl-theme") || "auto";
  } catch {
    return "auto";
  }
}

function applyTheme(mode) {
  const dark = mode === "dark" || (mode === "auto" && window.matchMedia("(prefers-color-scheme: dark)").matches);
  document.documentElement.setAttribute("data-bs-theme", dark ? "dark" : "light");
}

/** Bootstrap's own objects (the bundle is a classic script): a dialog, a toast. */
export function bootstrap() {
  return window.bootstrap;
}
