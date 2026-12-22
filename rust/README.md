# MatboHub in Rust

The Hub's window and engine, rewritten in Rust on GPUI (Apache-2.0). It lives beside the WebView
build in `ui/` and `src/`, not on top of it: nothing here changes the build the owner uses every
day. The old build keeps shipping until this one is proven on his machine.

## Why the split

One workspace, four jobs, one rule: the window knows nothing about disks and the engine knows
nothing about pixels. That is what lets the data, the engine and the platform layer be tested on a
plain Linux runner in seconds, while the window is built on Windows and on both Mac architectures.

| Crate | What it owns | Depends on |
| --- | --- | --- |
| `mh-core` | The catalog, version rules, the grid maths, the approved motion, the colours, the words | nothing but serde |
| `mh-engine` | Download with resume, SHA-256, unpack, swap in, roll back, the installed registry | serde, sha2, zip, ureq |
| `mh-platform` | Data folders, the remembered window, screens and DPI, notifications, the tray and taskbar traits | serde |
| `mh-ui` | The window: rail, toolbar, billboard, cards, skeleton, motion | gpui, mh-core |
| `mh-app` | The binary: logging, the crash record, the catalog cache, opening the window | all of the above |

## Build

```sh
cd rust
cargo test -p mh-core -p mh-engine -p mh-platform   # no window, no GPU, no OS window server
cargo run -p mh-app                                 # the window
```

Builds come out of GitHub Actions (`.github/workflows/rust-hub.yml`): Windows x64, macOS x86_64 and
macOS arm64, plus a real screenshot of the running window. The owner's machine has no Rust
toolchain, and does not need one.

## What is in the first milestone

- The workspace above, with the catalog, version, layout, motion, theme and language crates covered
  by tests that run without a window.
- The home page drawn by GPUI from the catalog the repo publishes: billboard with arrows and dots,
  the sections, the cards with their art, icon, name, version and one action, the auto-fit grid with
  a ceiling of four columns, the skeleton at the real card size, and the approved motion (200ms,
  `cubic-bezier(.22, 1, .36, 1)`, 20ms between cards, artwork 280ms, words 180ms, no icon splash).
- Arabic and English from the first line, taken from the same `ui/i18n/*.json` the WebView build
  uses, with the window mirroring for Arabic.
- The engine: resumable download, SHA-256 check, safe unpack, swap in with the previous version
  kept, roll back.
- Logging that flushes every line, a crash file written and synced before the process ends, and a
  start marker that reports a run which never got as far as a window.

## What is not in it yet

- The other pages (Apps, Themes, Settings, the app page, the Builder).
- The buttons are wired to the app and logged, but install and update are not executed: the engine
  exists and is tested, and the step that puts a file into place on a real machine is next.
- The tray icon and the taskbar/dock progress bar. GPUI has neither, and both need a handle to the
  platform window that it keeps private. `mh-platform` declares the shape and says so plainly.
- Live refresh of the catalog inside a running window: today a launch reads the checked copy and
  refreshes the cache for the next launch.

## The catalog and its signature

`mh-core::signature` checks `catalog.json` with RSA PKCS#1 v1.5 over SHA-256, the same scheme
`tools/catalog/sign.mjs` signs with and the WebView build verifies. The public key is read from
`crates/mh-core/assets/catalog-public-key.pem`, which is **empty in the repo today**, so the Hub
reports the catalog as unsigned instead of pretending it was checked. Drop the public half in that
file and the check switches on with no other change.
