# The Builder, Mac side: what the shell answers

This is the contract between the Mac shell and the Builder page in the shared UI. The page is
drawn by `ui/` and owned by the Windows side; everything below is what the Mac shell provides so
that one page works on both platforms. Nothing here needs the page to know anything about Swift.

## Where the row sits

Its own sidebar row, after Themes and before Settings, which is where it sits on Windows (there
it is Home, Apps, Updates, Themes, Builder, What's new, Settings; the Mac sidebar has no What's
new row). The row is only drawn when the shell says the machine lock is open, and the route falls
back to Apps when it is not, the same way the Windows shell hides it
(`src/MatboHub.Windows/MainWindow.xaml.cs:62`).

## The machine lock

`builder:state` carries `unlocked`. Nothing else decides it. A locked Mac answers `unlocked:false`,
every mutating command refuses, and the page should not draw the row.

## Commands the page sends

All of them go through the one bridge (`{id, method, args}` in, `{id, result}` or `{id, error}` back).

| method | args | result |
| --- | --- | --- |
| `builder:state` | — | `{unlocked, toolchain:{found,version,path}, projects:[row], running, steps:[name], root, logs, installRoot}` |
| `builder:choose` | `{kind: "folder"｜"zip"}` | `{path}`; an error when nothing was picked |
| `builder:add` | `{kind, path}` | `{row}`; an error carries the sentence to show |
| `builder:build` | `{id}` | `true`; the work continues as events |
| `builder:cancel` | `{id}` | `true` |
| `builder:remove` | `{id}` | `true` |
| `builder:openLog` | `{id}` | `true`; error when there is no log yet |
| `builder:installTools` | — | `true`, or the reason Apple's installer did not open |

`builder:choose` is the shell opening the folder or file picker, because the page cannot. The page
sends the returned path straight back with `builder:add`.

## Events the shell pushes

| event | data |
| --- | --- |
| `builder:step` | `{id, step: 0-4, name, state: "waiting"｜"running"｜"done"｜"skipped"｜"failed"}` |
| `builder:line` | `{id, time: "HH:mm:ss", text}` |
| `builder:counts` | `{id, warnings, errors}` |
| `builder:install` | `{id, percent: 0-100, stage}` — the same strip the Updates page already draws |
| `builder:done` | `{id, ok, cancelled, version, message, failedStep, duration, logPath}` |
| `state.changed` | the existing event: the rows are pushed again after a build |

The five step names are `Read project`, `Resolve`, `Build`, `Package`, `Register`. They are the
Windows steps with the .NET restore replaced by the Swift package resolve.

## A project row

```
{id, name, detail, version, built, builtAt, duration, status, logPath, running,
 message?, failedStep?, at?}
```

`status` is `never`, `built` or `failed`; `message`, `failedStep` and `at` are only there when it
is `failed`. `version` is what the manifest says it will build, `built` is what the last local
build installed.

## The contract file

`hubbuild.json` in the project folder, the same name and the same keys as Windows:
`id`, `name`, `description`, `icon`, `version`, `build`, `workingDirectory`, `output`,
`launchAfterInstall`, and `app` where Windows says `exe` (the bundle name, with or without `.app`;
`exe` is accepted as an alias). `version` may be left out, and then it is read from the built
bundle's `Info.plist`.

There is no default recipe. A bare `swift build` produces an executable, not an app bundle, so a
folder with a `Package.swift` and no `hubbuild.json` is refused with a sentence that says exactly
that.

## What the page can show about this Mac

`toolchain.found` is true when `xcode-select -p` answers and a `swift` binary exists where it
points. `toolchain.version` is the number from `swift --version` (`6.2`). When `found` is false
the page offers one button, `builder:installTools`, which opens Apple's own Command Line Tools
installer. The shell never installs a compiler silently, and the probe never opens that dialog.

## A built app in All apps

The Mac Hub's list comes from `catalog.json` inside the bundle, so an app the Builder made is
recorded in `~/Library/Application Support/MatboHub/Builder/apps.json` and merged into the rows
with `local: true`, no repo, no release URL, `update: false`, and `installed` read from the bundle
in place. Its icon, when there is one, is served at `local/<id>.png` from the Builder's own folder.
