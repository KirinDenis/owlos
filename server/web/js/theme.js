// The theme, set before the page is drawn (so it never flashes the other one):
// the person's own choice (the button in the bar above), else the system's.
(function () {
  var saved = null;
  try {
    saved = localStorage.getItem("owl-theme");
  } catch (e) {
    saved = null;
  }

  var dark = saved === "dark" || (saved !== "light" && window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches);
  document.documentElement.setAttribute("data-bs-theme", dark ? "dark" : "light");
}());
