# hub.bridge.v1

One contract, two shells. The UI asks; the shell answers. The UI never touches a platform API.

## Transport

Mac: `window.webkit.messageHandlers.hub.postMessage(msg)`
Windows: `window.chrome.webview.postMessage(msg)`

Both send the same envelope, exactly as `ui/js/bridge.js` sends it:

```js
{ id: 12, method: "catalog:rows", args: {} }
```

The shell answers on the main thread with the same id: a result or an error, never both.

```js
window.hubReceive({ id: 12, result: { rows: [ /* one app object per app */ ] } })
window.hubReceive({ id: 12, error: "Unknown command: catalog:rows" })
```

On the Mac the answer goes through `window.hubReceive(json)`; on Windows the same JSON arrives as
`event.data` on the webview's `message`. The page sees only the two callbacks and never learns
which shell answered.

The shell pushes events the same way, with no id:

```js
window.hubReceive({ event: "download.progress", data: { id: "transfer", pct: 42.5, text: "12.4 MB/s" } })
```

`ui/js/bridge.js` is the only file that knows which transport it is on. It exports
`invoke(method, args) -> Promise`, `notify(event, data)` for a message that wants no answer, and
`on(event, handler) -> unsubscribe`.

## Commands the UI sends

These are the calls the shipped pages make today, and both shells answer every one of them. A
shell that answers only some of them is the bug, not a permitted difference.

| method | args | answers with |
|---|---|---|
| `catalog:rows` | - | `{rows: [app, ...]}`, one app object each, see below |
| `catalog:refresh` | - | `{rows}` and a `state.changed`; the page repaints on the event, not on the answer |
| `settings:get` | - | `{palette, lang, animation, autoReport}`, and any of `accent`, `checkEvery`, `channel`, `followSystem` a shell keeps |
| `settings:set` | any of those keys | `true` |
| `transfer:list` | - | `{transfers: [...]}`, empty when nothing is copying |
| `app:install` | `{id}` | `true`, then `update:started`, `transfer:progress`, `update:result` |
| `report:preview` | - | `{included: [line, ...], characters}`, built but not sent |
| `report:send` | `{id?}` | `{ok, message, number?}`, plus `path` on the Mac |
| `shell:metrics` | - | `{version, titlebarInset}`, and `platform`, `minimumWidth`, `minimumHeight` when a shell knows them |
| `shell:facts` | - | `{rows: [{k, v}]}` for `os`, `machine`, `memory`, `graphics`, `hub` |
| `shell:openFolder` | `{which, id?}` | see the menus below |
| `shell:openUrl` | `{url}` | see the menus below |
| `shell:copy` | `{text}` | see the menus below |
| `shell:about` | - | `{version, commit, logPath, dataPath}` |
| `window:minimise` / `window:maximise` / `window:close` | - | `true` |

`palette` is the key the page reads for the theme, and the page writes `palette` back. A shell
that stores the same setting under another name has to answer `palette` anyway, or the choice
does not survive a restart.

The Mac engine also answers `app:open`, `app:reveal`, `app:page`, `app:rollback`,
`app:uninstall`, `app:uninstall-info`, and the first build's names (`shell.info`, `state.get`,
`settings.get`, `settings.set`, `catalog.refresh`, `app.download`, `download.cancel`,
`hardware.get`). No page calls any of those; they stay for the older surface and are not part of
this contract.

## Events the shell pushes

These are the ones the pages listen to. Each carries `{event, data}` in the envelope above.

| event | data |
|---|---|
| `catalog:rows` | `{rows}`, sent after a refresh finishes |
| `update:started` | `{id, version}` |
| `transfer:progress` | `{id, pct, text, bytes, total, rate, eta}` |
| `update:result` | `{id, ok, cancelled?, message?}` |
| `state.changed` | `{apps, hardware}` |
| `settings.changed` | `{key, value}` |
| `system.appearance` | `"light"` or `"dark"` |
| `toast` | `{message}` |
| `install.done` | `{id, folder?, version?}`; `folder` is the directory the app went into, and the page says where it went when it is not `/Applications` |

The Mac engine also emits the first build's `download.progress`, `download.done`,
`download.failed`, `install.progress` and `install.failed`. No page listens to them; they are
not part of this contract.

## An app object

```json
{
  "id": "transfer", "name": "Transfer", "name_ar": "الناقل",
  "inst": "1.0.7", "latest": "1.0.9", "update": true,
  "icon": "img/transfer-256.png", "card": "img/transfer-card.png", "hero": "img/transfer-hero.png",
  "size": "121 MB", "published": "Dec 6, 2026", "repo": "magdy111/MatboHub",
  "releaseUrl": "https://github.com/magdy111/MatboHub/releases",
  "shots": ["img/transfer-1-main-c.png", "img/transfer-2-failures-c.png"],
  "history": [["1.0.9", "Dec 6, 2026", "downloaded"], ["1.0.7", "Dec 5, 2026", "installed"]],
  "notes_en": ["..."], "notes_ar": ["..."]
}
```

Image paths are relative to the UI root. The shell may serve them from the bundle or from a
cache, but the paths do not change.

`repo` and `releaseUrl` are what the app page's menu acts on: the release page it opens and the
link it copies. An app with no repo carries both empty, and the page then sends nothing rather
than a broken link.

## The two "..." menus

One on the app page, one in the toolbar. Both shells answer with data only, and the page owns
every word of it. A sentence built inside a shell can only ever be English, and the person
reading may be reading Arabic.

| method | args | result |
|---|---|---|
| `shell:openFolder` | `{which: "app"\|"logs"\|"data", id?}` | `{ok: true, path}` or `{ok: false, code, path?}` |
| `shell:openUrl` | `{url}` | `{ok: true}` or `{ok: false, code}` |
| `shell:copy` | `{text}` | `{ok: true}` or `{ok: false, code}` |
| `shell:about` | - | `{version, commit, logPath, dataPath}` |

A failure comes back as a code, and only a code:

| code | what it means |
|---|---|
| `not_found` | the folder is not there. `path` carries the folder that was looked for |
| `not_web_address` | the string is not an `http` or `https` address, so nothing was opened |
| `nothing_to_copy` | there was no text to put on the clipboard |
| `not_permitted` | the system refused: the folder would not open, the link would not open, or the clipboard refused the write |

`ui/js/app.js` (`menuError`) turns a code into the reader's language from `i18n`
(`menu_err_not_found`, `menu_err_not_web`, `menu_err_nothing_to_copy`,
`menu_err_not_permitted`), and adds `path` after it when there is one. A code the page does not
know is shown as itself rather than swallowed, so a new code is visible on screen the first day
it exists.

Each shell writes its own log line in English, with the path and the reason, because the log is
what a report is built from. The wording a person reads never comes from the log.

`which: "app"` is that app's own data folder, not the bundle: the Mac answers
`~/Library/Application Support/<name>` (or its container) and Windows answers the app's folder
under LocalAppData, so both mean the same thing to the person pressing it.

## The only permitted platform difference

The shell sets `<html class="platform-mac">` or `platform-windows` and may set
`--titlebar-inset-start` / `--titlebar-inset-end`. Nothing else branches by platform: no page,
no component, no stylesheet.

## What the Mac shell does with an install

Install replaces the bundle and keeps the previous one in
`~/Library/Application Support/MatboHub/Replaced Apps/<name>-<stamp>.app`. Removal moves the
bundle to the Trash and touches no app data. The first build's command names are still answered
by the Mac engine for the older surface, but nothing in `ui/` calls them.
