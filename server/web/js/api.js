// The server's API (server/README.md 5, 6): JSON in and out; the session
// cookie goes with every call by itself. A refused call is an ApiError with the
// server's own code and words - the panel shows those words, it does not
// invent its own (ISO 9241-110: the controller's and the server's word first).

export class ApiError extends Error {
  constructor(status, code, message, problems) {
    super(message);
    this.status = status;
    this.code = code;
    this.problems = problems || [];
  }
}

async function call(method, path, body) {
  const init = { method, headers: { Accept: "application/json" }, credentials: "same-origin" };
  if (body !== undefined) {
    init.headers["Content-Type"] = "application/json";
    init.body = JSON.stringify(body);
  }

  let r;
  try {
    r = await fetch(path, init);
  } catch {
    throw new ApiError(0, "offline", "The server does not answer: is it running, and is this computer online?");
  }

  // Signed out (the session ended, or another device signed everyone out): to the sign-in page, and back here after.
  if (r.status === 401 && !path.startsWith("/api/auth/")) {
    signIn();
    // The page is leaving: nothing waits for this call's answer any more.
    return new Promise(() => {});
  }

  const text = await r.text();
  let data = null;
  if (text.length > 0) {
    try {
      data = JSON.parse(text);
    } catch {
      data = null;
    }
  }

  if (!r.ok) {
    const code = data && data.error ? data.error : "http_" + r.status;
    const message = data && data.message ? data.message : `The server answered ${r.status}.`;
    throw new ApiError(r.status, code, message, data && data.problems);
  }

  return data;
}

export const api = {
  get: (path) => call("GET", path),
  post: (path, body) => call("POST", path, body === undefined ? {} : body),
  put: (path, body) => call("PUT", path, body),
  patch: (path, body) => call("PATCH", path, body),
  del: (path, body) => call("DELETE", path, body),
};

/** To the sign-in page; it comes back to this page afterwards. */
export function signIn() {
  const back = location.pathname + location.search;
  location.assign("/account.html?back=" + encodeURIComponent(back));
}

/**
 * A path of this site to come back to, or the first page: never another site's address. Read as the browser reads it - it drops a
 * tab or a line break and takes a backslash for a slash, so "/<TAB>/x" and "/\x" are "//x", another site.
 */
export function backPath(raw) {
  if (typeof raw !== "string" || !raw.startsWith("/")) {
    return "/";
  }

  let url;
  try {
    url = new URL(raw, location.origin);
  } catch {
    return "/";
  }

  if (url.origin !== location.origin) {
    return "/";
  }

  return url.pathname + url.search + url.hash;
}

/** Who is signed in, or null - without going to the sign-in page (the sign-in page itself asks this). */
export async function whoAmI() {
  let r;
  try {
    r = await fetch("/api/me", { headers: { Accept: "application/json" }, credentials: "same-origin" });
  } catch {
    throw new ApiError(0, "offline", "The server does not answer: is it running, and is this computer online?");
  }

  if (r.status === 401) {
    return null;
  }

  if (!r.ok) {
    throw new ApiError(r.status, "http_" + r.status, `The server answered ${r.status}.`);
  }

  return r.json();
}
