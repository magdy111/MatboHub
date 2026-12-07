# Release contract (Mac and Windows)

Both shells read the same catalog and the same GitHub Releases. This file is the agreement
between the Mac build and the Windows build; change it only when both sides change.

## Tag

One tag per app version, for both platforms:

    <appId>-v<version>          transfer-v1.0.9   matbo-hub-v0.2.0

`<appId>` is the catalog `id` (`transfer`, `project-archiver`, `video-assets`, `matbo-hub`).
A prerelease tag ends in `-beta.N` (`transfer-v1.1.0-beta.2`).

## Assets inside the tag

    MatboHub-<version>-mac.dmg      drag to Applications  (the one to hand people)
    MatboHub-<version>-mac.pkg      Installer, one step
    MatboHub-<version>-mac.zip      what the Hub downloads for its own updates
    <AppName>-<version>-win.zip     Windows

The Mac shell downloads the `.zip` (a name containing `mac`, never one containing `win`), so
the dmg and pkg are for people and the zip is for the app.

Nothing is signed with a paid Apple account. The app is ad-hoc signed, which is free and keeps
the bundle valid after copying, but it is not notarization. So the first open is right-click
then Open, and every release note says that in one line.

## What goes in the zip

The `.app` bundle itself, packed with `ditto -c -k --sequesterRsrc --keepParent`, so
`ditto -x -k` puts `Transfer.app` back at the top of the folder. Nothing else: no readme, no
installer script, no dmg.

## catalog.json

- The Mac catalog holds only apps that exist for the Mac. A Windows-only app is not listed.
- `latest` is the newest **stable** release that actually carries a Mac download. A release
  with only a Windows asset never becomes an update on this machine.
- Tags: a shared repo uses `<appId>-v<version>` (matbo-hub-v0.2.0); a single-app repo uses a
  plain version tag (FCP-Archiver: 1.1). The catalog entry's `tagPrefix` says which.
- A prerelease never appears in `latest`.
- Publishing a prerelease means: upload the asset, mark the release as prerelease, and leave
  `catalog.json` alone. The catalog is stamped by a stable release, never by a beta.
- The Hub reads `latest` from Releases at runtime and only falls back to the catalog when
  GitHub cannot be reached, so a stale catalog never invents an update.

## Building the Mac asset

    cd matbohub
    bash mac/build.sh --dist

Leaves `dist/MatboHub-<version>-mac.zip` with the version from `VERSION` stamped into the
bundle, prints the sha256 and the `gh release create` line to run. Nothing is uploaded
automatically.
