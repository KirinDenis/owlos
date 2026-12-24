# Bootstrap 5.3.3, kept here

The panel's styles and its few scripts (dropdowns, dialogs, tooltips): the
site's Content-Security-Policy loads nothing from elsewhere, so the two files
are served from the site itself.

| File | Bytes | SHA-384 (as the project publishes it for SRI) |
|---|---|---|
| `bootstrap.min.css` | 232,803 | `sha384-QWTKZyjpPEjISv5WaRU9OFeRpok6YctnYmDr5pNlyT2bRjXh0JMhjY6hW+ALEwIH` |
| `bootstrap.bundle.min.js` | 80,721 | `sha384-YvpcrYf0tY3lHB60NNkmXc5s9fDVZLESaAA55NDzOxhy9GkcIdslK1eN7N6jIeHz` |

Taken unchanged from the project's own distribution
(`https://cdn.jsdelivr.net/npm/bootstrap@5.3.3/dist/`), as the project's
"Download" page points to it. The bundle carries Popper. MIT licence: `LICENSE`.

To take a newer version: put its two files here, check them against the
hashes the project publishes, and write the new numbers above.
