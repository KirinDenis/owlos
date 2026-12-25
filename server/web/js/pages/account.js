// Account (account.html): signing in, making an account, a forgotten
// password; the links of the mails (#verify=, #reset=); and, signed in, the
// person's own account - name, password, e-mail, where they are signed in,
// their data, deleting it all (server/README.md 5).

import { h, fill, byId, owl } from "../dom.js";
import { api, whoAmI, backPath } from "../api.js";
import * as fmt from "../format.js";
import { shell, say } from "../shell.js";

const main = byId("main");
const params = new URLSearchParams(location.search);
const back = backPath(params.get("back"));
const MIN_PASSWORD = 10;

const hash = new URLSearchParams(location.hash.slice(1));
// The link's token leaves the address at once: a reload does not use it twice, a shared screen does not show it.
if (location.hash) {
  history.replaceState(null, "", location.pathname + location.search);
}

if (hash.get("reset")) {
  signedOut();
  resetPassword(hash.get("reset"));
} else {
  const verifyToken = hash.get("verify");
  let note = null;
  if (verifyToken) {
    try {
      await api.post("/api/auth/verify", { token: verifyToken });
      note = { kind: "success", text: "Your e-mail is confirmed." };
    } catch (e) {
      note = { kind: "danger", text: e.message };
    }
  }

  let me = null;
  try {
    me = await whoAmI();
  } catch (e) {
    // the server does not answer: the sign-in card says so, not a page left at "Loading..."
    note = { kind: "danger", text: e.message };
  }

  if (me) {
    await shell("account", "Account");
    account(me, note);
  } else {
    signedOut();
    signIn(note);
  }
}

// -- signed out: one card in the middle --------------------------------------------

function signedOut() {
  byId("side").remove();
  byId("top").remove();
  byId("shell").classList.remove("owl-shell");
  document.title = "Sign in · OWLOS";
}

function card(...children) {
  return h("div", { class: "owl-sign" },
    h("a", { class: "owl-brand", href: "/" }, owl(), "OWLOS"),
    h("div", { class: "owl-card" }, h("div", { class: "owl-body pt-4" }, children)));
}

function signIn(note) {
  const tabs = [
    { id: "in", word: "Sign in", make: signInForm },
    { id: "new", word: "New account", make: registerForm },
    { id: "lost", word: "Forgot the password", make: recoverForm },
  ];
  const panel = h("div", { id: "sign-panel", role: "tabpanel" });
  const buttons = tabs.map((t) => h("button", { type: "button", class: "nav-link", role: "tab", id: `tab-${t.id}`, "aria-controls": "sign-panel" }, t.word));
  const show = (i) => {
    buttons.forEach((b, j) => {
      b.classList.toggle("active", i === j);
      b.setAttribute("aria-selected", String(i === j));
      b.tabIndex = i === j ? 0 : -1;
    });
    panel.setAttribute("aria-labelledby", `tab-${tabs[i].id}`);
    fill(panel, tabs[i].make((j) => show(j)));
    const first = panel.querySelector("input");
    if (first) {
      first.focus();
    }
  };
  buttons.forEach((b, i) => {
    b.addEventListener("click", () => show(i));
    b.addEventListener("keydown", (e) => {
      if (e.key === "ArrowRight" || e.key === "ArrowLeft") {
        const next = (i + (e.key === "ArrowRight" ? 1 : buttons.length - 1)) % buttons.length;
        show(next);
        buttons[next].focus();
      }
    });
  });
  fill(main, card(
    note ? h("div", { class: `alert alert-${note.kind}`, role: "status" }, note.text) : null,
    h("div", { class: "nav nav-pills nav-fill mb-4 owl-small", role: "tablist", "aria-label": "Signing in" }, buttons),
    panel));
  show(0);
}

/** A labelled input with its help and its error, tied together for a screen reader. */
function field(id, label, attrs = {}, help = null) {
  const input = h("input", { class: "form-control", id, name: id, required: true, ...attrs,
    "aria-describedby": [help ? `${id}-help` : null, `${id}-error`].filter((x) => x).join(" ") });
  const error = h("div", { class: "invalid-feedback", id: `${id}-error` });
  const wrap = h("div", { class: "mb-3" },
    h("label", { class: "form-label", for: id }, label),
    input,
    help ? h("div", { class: "form-text", id: `${id}-help` }, help) : null,
    error);
  return {
    wrap,
    input,
    value: () => input.value,
    wrong(text) {
      input.classList.add("is-invalid");
      error.textContent = text;
      input.focus();
    },
    clear() {
      input.classList.remove("is-invalid");
      error.textContent = "";
    },
  };
}

/**
 * A form that sends itself: the fields, its button, a place for the answer.
 * send() returns the words of a success; a refusal goes to the field it is about
 * (codes: the field ids in fieldOf), else above the button.
 */
function form(fields, button, send, fieldOf = {}) {
  const alert = h("div", { class: "alert d-none", role: "alert" });
  const submit = h("button", { type: "submit", class: "btn btn-primary w-100" }, button);
  const el = h("form", { novalidate: true }, fields.map((f) => f.wrap), alert, submit);
  el.addEventListener("submit", async (e) => {
    e.preventDefault();
    fields.forEach((f) => f.clear());
    alert.className = "alert d-none";
    const missing = fields.find((f) => f.input.required && f.value().trim() === "");
    if (missing) {
      missing.wrong("This is needed.");
      return;
    }

    submit.disabled = true;
    try {
      const words = await send();
      if (words) {
        alert.className = "alert alert-success";
        alert.textContent = words;
        say(words);
      }
    } catch (err) {
      const f = fieldOf[err.code];
      if (f) {
        f.wrong(err.message);
      } else {
        alert.className = "alert alert-danger";
        alert.textContent = err.message;
      }
    } finally {
      submit.disabled = false;
    }
  });
  return el;
}

function signInForm() {
  const email = field("in-email", "E-mail", { type: "email", autocomplete: "username" });
  const password = field("in-password", "Password", { type: "password", autocomplete: "current-password" });
  const code = field("in-code", "Code from the authenticator", { inputmode: "numeric", autocomplete: "one-time-code", required: false });
  code.wrap.classList.add("d-none");
  return form([email, password, code], "Sign in", async () => {
    const body = { email: email.value().trim(), password: password.value() };
    if (!code.wrap.classList.contains("d-none")) {
      body.totp = code.value().trim();
    }

    try {
      await api.post("/api/auth/login", body);
    } catch (e) {
      if (e.code === "totp_required") {
        code.wrap.classList.remove("d-none");
        code.input.required = true;
        code.wrong(e.message);
        return null;
      }

      throw e;
    }

    location.assign(back);
    return null;
  }, { bad_email: email, bad_totp: code });
}

function registerForm() {
  const name = field("new-name", "Your name", { autocomplete: "name", maxlength: 40, required: false }, "As the panel greets you; it can stay empty.");
  const email = field("new-email", "E-mail", { type: "email", autocomplete: "email" }, "A link comes to it: the account works once the link is opened.");
  const password = field("new-password", "Password", { type: "password", autocomplete: "new-password", minlength: MIN_PASSWORD },
    `${MIN_PASSWORD} characters at least; a few words in a row are easy to remember and hard to guess.`);
  return form([name, email, password], "Make the account", async () => {
    await api.post("/api/auth/register", { email: email.value().trim(), password: password.value(), name: name.value().trim() || null });
    return "Check your mail: open the link in it, then sign in here.";
  }, { bad_email: email, weak_password: password, bad_name: name });
}

function recoverForm() {
  const email = field("lost-email", "E-mail", { type: "email", autocomplete: "email" }, "A link to set a new password comes to it, if the address has an account.");
  return form([email], "Send the link", async () => {
    await api.post("/api/auth/recover", { email: email.value().trim() });
    return "If the address has an account here, the link is on its way: it works for 30 minutes, once.";
  }, { bad_email: email });
}

function resetPassword(token) {
  const password = field("reset-password", "New password", { type: "password", autocomplete: "new-password", minlength: MIN_PASSWORD },
    `${MIN_PASSWORD} characters at least.`);
  const done = h("p", { class: "mt-3 mb-0 d-none" }, h("a", { href: "/account.html" }, "Sign in with it"));
  fill(main, card(
    h("h2", { class: "h5 mb-3" }, "Set a new password"),
    form([password], "Set it", async () => {
      await api.post("/api/auth/reset", { token, password: password.value() });
      done.classList.remove("d-none");
      return "The new password is set. Every place you were signed in is signed out.";
    }, { weak_password: password }),
    done));
  password.input.focus();
}

// -- signed in: the account ---------------------------------------------------------

function section(title, ...children) {
  return h("section", { class: "owl-card" },
    h("header", null, h("h3", null, title)),
    h("div", { class: "owl-body" }, children));
}

function smallForm(fields, button, send, fieldOf, danger = false) {
  const f = form(fields, button, send, fieldOf);
  const submit = f.querySelector("button[type=submit]");
  submit.classList.remove("w-100");
  if (danger) {
    submit.classList.replace("btn-primary", "btn-danger");
  }

  return f;
}

function account(me, note) {
  const name = field("me-name", "Name", { value: me.name || "", maxlength: 40, autocomplete: "name", required: false });
  const oldPassword = field("pw-old", "Password now", { type: "password", autocomplete: "current-password" });
  const newPassword = field("pw-new", "New password", { type: "password", autocomplete: "new-password", minlength: MIN_PASSWORD }, `${MIN_PASSWORD} characters at least.`);
  const oldEmail = field("em-old", "The address now", { type: "email", autocomplete: "email" }, "For safety: the address this account has now.");
  const newEmail = field("em-new", "The new address", { type: "email", autocomplete: "email" }, "A link goes to it; the change is made when it is opened.");
  const emPassword = field("em-password", "Password", { type: "password", autocomplete: "current-password" });
  const delPassword = field("del-password", "Password", { type: "password", autocomplete: "current-password" });
  const delWord = field("del-word", "Type DELETE to be sure", { autocomplete: "off" });
  const sessions = h("div", null, h("p", { class: "owl-muted" }, "Loading..."));

  fill(main,
    note ? h("div", { class: `alert alert-${note.kind}`, role: "status" }, note.text) : null,
    me.verified ? null : h("div", { class: "alert alert-warning" }, "Your e-mail is not confirmed yet: open the link in the mail."),
    h("div", { class: "owl-phi" },
      h("div", { class: "owl-stack" },
        section("You",
          smallForm([name], "Save the name", async () => {
            const r = await api.patch("/api/me", { name: name.value().trim() || null });
            return `Saved: the panel calls you ${r.name}.`;
          }, { bad_name: name })),
        section("Password",
          smallForm([oldPassword, newPassword], "Change the password", async () => {
            await api.post("/api/me/password", { old: oldPassword.value(), new: newPassword.value() });
            oldPassword.input.value = "";
            newPassword.input.value = "";
            return "The password is changed.";
          }, { bad_password: oldPassword, weak_password: newPassword })),
        section("E-mail",
          smallForm([oldEmail, newEmail, emPassword], "Change the e-mail", async () => {
            await api.post("/api/me/email", { old: oldEmail.value().trim(), email: newEmail.value().trim(), password: emPassword.value() });
            emPassword.input.value = "";
            return "A link went to the new address: the change is made when it is opened.";
          }, { wrong_email: oldEmail, bad_email: newEmail, bad_password: emPassword }))),
      h("div", { class: "owl-stack" },
        section("Where you are signed in", sessions),
        section("Your data",
          h("p", { class: "owl-muted" }, "Everything the site keeps about you and your controllers, in one file."),
          h("a", { class: "btn btn-outline-secondary", href: "/api/me/export", download: "owlos-my-data.json" }, "Download it")),
        section("Delete the account",
          h("p", { class: "owl-muted" }, "The account, its controllers and all their history go, at once and for good. The controllers stop being let in."),
          smallForm([delPassword, delWord], "Delete everything", async () => {
            if (delWord.value().trim() !== "DELETE") {
              delWord.wrong("Type DELETE, in capitals.");
              return null;
            }

            await api.del("/api/me", { password: delPassword.value() });
            location.assign("/account.html");
            return null;
          }, { bad_password: delPassword }, true)))));
  loadSessions(sessions);
}

async function loadSessions(box) {
  let list;
  try {
    list = await api.get("/api/me/sessions");
  } catch (e) {
    fill(box, h("div", { class: "alert alert-danger" }, e.message));
    return;
  }

  const rows = list.map((s) => {
    const end = s.current ? h("span", { class: "badge text-bg-primary" }, "this one")
      : h("button", { type: "button", class: "btn btn-sm btn-outline-secondary" }, "Sign it out");
    if (!s.current) {
      end.addEventListener("click", async () => {
        end.disabled = true;
        await api.del(`/api/me/sessions/${s.id}`);
        loadSessions(box);
      });
    }

    return h("li", { class: "list-group-item d-flex align-items-center gap-3" },
      h("div", { class: "me-auto" },
        h("div", null, s.device || "a browser"),
        h("div", { class: "owl-small owl-muted" }, `since ${fmt.moment(s.created)}, last ${fmt.ago(s.lastUsed)}`)),
      end);
  });
  const everywhere = h("button", { type: "button", class: "btn btn-outline-danger mt-3" }, "Sign out everywhere");
  everywhere.addEventListener("click", async () => {
    everywhere.disabled = true;
    await api.post("/api/auth/logout-all");
    location.assign("/account.html");
  });
  fill(box, h("ul", { class: "list-group" }, rows), everywhere);
}
