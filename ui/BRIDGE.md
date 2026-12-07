# hub.bridge.v1

One contract, two shells. The UI asks; the shell answers. The UI never touches a platform API.

## Transport

Mac: `window.webkit.messageHandlers.hub.postMessage(msg)`
Windows: `window.chrome.webview.postMessage(msg)`

Both send the same envelope:

```js
{ id: "r12", cmd: "app.open", args: { id: "transfer" } }
```

The shell answers by evaluating, on the main thread:

```js
window.__hub.resolve("r12", true, { /* data */ })   // or
window.__hub.resolve("r12", false, { message: "..." })
```

The shell pushes events the same way:

```js
window.__hub.emit("download.progress", { id: "transfer", pct: 42.5, text: "12.4 MB/s" })
```

`ui/js/bridge.js` is the only file that knows which transport it is on. It exposes
`Hub.bridge.request(cmd, args) -> Promise` and `Hub.bridge.on(event, fn)`.

## Commands the UI sends

| cmd | args | answers with |
|---|---|---|
| `shell.info` | none | `{platform, contract, appVersion}` |
| `state.get` | none | `{apps: [...], hardware: {...}}` |
| `catalog.refresh` | none | `{checkedAt}` |
| `app.download` | `{id}` | `true` when it starts; progress arrives as events |
| `download.cancel` | `{id}` | `true` |
| `app.install` | `{id}` | `true` |
| `app.open` | `{id}` | `true` |
| `app.rollback` | `{id, version}` | `true` |
| `app.uninstall` | `{id}` | `true` |
| `settings.get` | none | `{palette, lang, animate, followSystem, autoReport}` |
| `settings.set` | any of those keys | `true` |
| `report.send` | `{id?}` | `true` |
| `hardware.get` | none | `{os, machine, memory, graphics, hub}` |

## Events the shell pushes

| event | data |
|---|---|
| `state.changed` | `{apps, hardware}` |
| `download.progress` | `{id, pct, text, bytes, total, rate, eta}` |
| `download.done` | `{id, version}` |
| `download.failed` | `{id, message}` |
| `install.progress` | `{id, pct, stage}` |
| `install.done` | `{id, version}` |
| `install.failed` | `{id, message}` |
| `app.launched` | `{id}` |
| `app.exited` | `{id}` |
| `settings.changed` | `{key, value}` |
| `system.appearance` | `"light"` or `"dark"` |
| `toast` | `{message}` |

## An app object

```json
{
  "id": "transfer", "name": "Transfer", "name_ar": "الناقل",
  "inst": "1.0.7", "latest": "1.0.9", "update": true,
  "icon": "img/transfer-256.png", "card": "img/transfer-card.png", "hero": "img/transfer-hero.png",
  "size": "121 MB", "published": "Dec 6, 2026", "repo": "magdy111/MatboHub",
  "shots": ["img/transfer-1-main-c.png", "img/transfer-2-failures-c.png"],
  "history": [["1.0.9", "Dec 6, 2026", "downloaded"], ["1.0.7", "Dec 5, 2026", "installed"]],
  "notes_en": ["..."], "notes_ar": ["..."]
}
```

Image paths are relative to the UI root. The shell may serve them from the bundle or from a
cache, but the paths do not change.

## The only permitted platform difference

The shell sets `<html class="platform-mac">` or `platform-windows` and may set
`--titlebar-inset-start` / `--titlebar-inset-end`. Nothing else branches by platform: no page,
no component, no stylesheet.

## Commands the Mac engine answers (build two)

| command | args | result |
| --- | --- | --- |
| `state.get` | - | `{apps, hardware, hub:{inst,latest}}` |
| `settings.get` / `settings.set` | palette, lang, animate, followSystem, autoReport, autoUpdate, checkEvery, channel | settings object |
| `catalog.refresh` | - | `{checkedAt}` |
| `app.open` | `{id}` | `true`, or an error if the bundle is not there |
| `app.reveal` | `{id}` | `true` (selects the bundle in Finder) |
| `app.download` | `{id}` | `true`, then `download.progress` / `download.done` / `download.failed` |
| `download.cancel` | `{id}` | `true` |
| `app.install` | `{id}` | `true`, then `install.progress` / `install.done` / `install.failed` |
| `app.rollback` | `{id}` | `true`, then `install.done` (`rolledBack:true`) |
| `app.uninstall` | `{id}` | `{trashed}`, then `install.done` (`removed:true`) |
| `report.send` | `{id}` | `{path}` |
| `hardware.get` | - | the hardware block |

Events: `state.changed`, `download.progress {id,pct,text,bytes,total,rate}`,
`download.done {id,version}`, `download.failed {id,message}`, `install.progress {id,pct,stage}`,
`install.done {id,version,rolledBack?,removed?,restart?}`, `install.failed {id,message}`,
`system.appearance`, `toast`.

Install replaces the bundle and keeps the previous one in
`~/Library/Application Support/MatboHub/Replaced Apps/<name>-<stamp>.app`. Removal moves the
bundle to the Trash and touches no app data.
