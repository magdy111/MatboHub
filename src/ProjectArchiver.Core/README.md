# Project Archiver, the engine

The part of the Windows rebuild that is not the window: format detection, the four project
adapters, the archive/verify/restore logic, and the app's own log and reports.

It is a plain .NET library on purpose. The window can only be compiled on Windows, so the only
way to prove the port before that happens is to keep everything that decides what happens to his
files in a library that builds and tests anywhere.

## What is in here

| Folder | What it does |
| --- | --- |
| `Xml/` | The small XML reader the Electron build carries, ported as it stands |
| `Formats/` | gzip, the RIFX chunk reader/writer, and one adapter per app: Premiere Pro, After Effects (`.aep`), After Effects XML (`.aepx`), DaVinci Resolve (`.drp`) |
| `Engine/` | scan, archive, verify, restore, the manifest, and the `.part` handling that keeps a failed run from leaving anything behind |
| `Diagnostics/` | the log, the settings file, and the report queue |

## What it deliberately does not do

- **Resolve clips compressed with zstd.** The Electron build shipped inside Electron 33, whose
  Node has no zstd, so those clips are counted as unreadable there too. This build does the same.
  Reading them is a small dependency away and is a decision for the user, not a silent change.
- **Anything about the window.** Tray, notifications, dialogs, the glass and the pages live in
  `src/ProjectArchiver.Windows`, which needs a Windows runner to compile.

## Parity, and how it is checked

`src/ProjectArchiver.Core.Tests` is the Electron build's own test suite, ported: the same real
project files from `src/ProjectArchiver/test/real`, the same synthetic 300-clip project, the same
assertions. Both suites pass on the same machine, and the real Premiere fixtures give the same
numbers in both (used / total / sequences):

```
v35.prproj             1 /   1 / 1
v38_2020.prproj        1 /   3 / 1
v43_2025.prproj       81 / 136 / 1
v45_bins.prproj        0 /   0 / 0
v45_offline.prproj     2 /   2 / 2
v45_retime.prproj      2 /   2 / 2
v45_sequence.prproj    1 /   1 / 1
v45_generators.prproj  2 /   2 / 2
```

Run them with:

```
dotnet test src/ProjectArchiver.Core.Tests
```
