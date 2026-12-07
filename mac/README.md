# MatboHub for Mac, build one

A native Swift shell around the shared web UI that Windows uses too. One UI, two shells, no fork.

## What this build does

- Real window: native traffic lights, real zoom and full screen, minimum 1100x760, position remembered.
- The approved Home page, drawn by the shared UI: hero, Updates, Installed, card hover, search filter.
- Six palettes, live, over .7s. Paper brings the light appearance with it.
- Arabic and English with a full RTL layout, switching instantly.
- The intro, the staggered reveals, the card-to-page morph, the page change.
- Animate the Hub switch: off means everything happens at once.
- Check again reads real GitHub Releases and updates the versions it shows.
- Open launches the installed app from /Applications.
- Menu bar item that keeps the Hub alive when the window closes.
- A hardware block filled from the real machine.

## What it does not do yet (build two)

- Downloading and installing an update, with the live rate and percentage.
- Rollback, restore this version.
- Sending a report.
- The Hub updating itself.

Those answers come back as "Not in this build yet" so nothing pretends to work.

## Build it

```
bash build.sh          # -> build/MatboHub.app
bash build.sh --open   # build and open
bash build.sh --install
```

Needs Swift only, which is already on this Mac (FCP-Archiver builds with it). No Xcode project,
no signing identity, no network at build time. The script copies `../ui` into the bundle, so the
app always ships exactly the shared UI folder, byte for byte.

## Layout

```
ui/                 the shared UI: index.html, css/, js/, img/, fonts/
mac/                this shell
  Package.swift
  Sources/MatboHub/ main, AppDelegate, HubWindow, WebHost, Bridge, Engine, StatusItem
  Packaging/Info.plist
  Resources/catalog.json
  build.sh
```

The shell never edits the UI. It sets two CSS variables and a root class at startup and serves
`ui/` over `app://hub/`, which is the Mac twin of the Windows shell's WebView2 virtual host.

## Notes for the next build

- Installing the Hub replaces the separate apps: their bundles are removed, their data and
  settings are left exactly where they are, and the Hub adopts those settings on first run.
  Removal has to be reversible, so a re-installed old app still finds its data.
- The download engine must report a real rate and percentage, not a simulated one.
