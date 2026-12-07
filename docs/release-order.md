# The order a Hub release has to be made in

Contract: `hub.release.v1`. This is written down because we got it wrong once at speed and it
would have cost the Windows users a working build.

## One tag publishes both platforms

A `matbo-hub-v<version>` tag starts two workflows:

- `release` builds the Windows app from the tagged commit and creates the release.
- `release-mac` builds the Mac app from the same commit, waits for that release, and attaches
  the dmg, pkg and zip to it.

So one tag publishes Windows binaries and Mac binaries. Neither side can publish alone.

## What that means before you tag

The tag has to sit on a commit that has both sides' work in it. If main is behind the branch a
shell is being built from, tagging from main publishes that shell's **older** code as a new
version - and the updater will offer it, because the version number went up.

That is not theoretical. On 2026-12-07 the Mac side tagged 0.2.5 from main while the Windows
empty-window fix (`c4997b4`) was still only on `feat/shared-ui`. The Windows job started
building Windows binaries without that fix. It was cancelled and the tag deleted before
anything was published, but the window was real: a Windows Hub would have taken a broken
build as an update.

## The rule

1. Merge the shell's work into main first, and make sure main is what you want both platforms
   to run.
2. Then tag once, from main.
3. If a shell needs to publish a fix on its own before the merge is ready, do not use the
   shared `matbo-hub-v` tag. There is no way to publish one platform from that tag; either
   wait, or add a separate workflow and a separate tag namespace first.

## Checking before a tag

- `git log origin/main --oneline -5` shows what the tag will build.
- The release page for the tag must end up with six assets: three Mac, three Windows.
- The Mac catalog only accepts a release that carries a Mac asset, so a Windows-only release
  can never become a Mac update. The reverse is not true: a release built from main carries
  Windows assets too, so it can become a Windows update.
