# The log and report contract

Contract id: `hub.log.v1`. Both shells write this log and post this body. It lives here, in the
repository, so the Windows shell and the Mac shell cannot drift into two different reports.

## The log file

One line per event, appended, UTF-8, no colours and no control characters:

```
yyyy-MM-dd HH:mm:ss [LEVEL] message
```

`LEVEL` is one of `INFO`, `WARN`, `ERROR`, `FATAL`. The message is one sentence, in English,
naming what happened and what it means; a failure adds ` :: ` and the exception's own text.

Every app in the family writes its own log in one folder, so the button in the Hub can put them
all in one file there and nobody has to be told a path:

- Windows: `%USERPROFILE%\Documents\Instinct Logs\hub.log`, and beside it `transfer.log`,
  `archiver.log` and `video-assets.log` from the apps. The elevated instance keeps its log beside
  its own state instead, in the profile of the person who asked for the install.
- macOS: `~/Documents/Instinct Logs/hub.log`

A folder that cannot be written to (a locked profile, a redirected Documents folder, permission
refused) falls back to the app's own folder, so a log is never lost to a permission problem.

The file is rotated by size, never truncated mid-line. A report carries the last 24000
characters of it, not the whole file.

## The report

```
POST https://matbo-hub-logs.magdy-matbouly.workers.dev/report
content-type: application/json
x-report-key: <the compiled key, the same string on both shells>
x-report-channel: public        (only from the public build; absent means private)
user-agent: MatboHub-Windows | MatboHub-macOS
```

```json
{
  "app": "matbo-hub",
  "appVersion": "0.1.62",
  "hubVersion": "0.1.62",
  "os": "Windows 11 26100 · 10.0.26100 | macOS 15.3 (24D60)",
  "kind": "crash | report | log",
  "summary": "one line: what happened",
  "log": "the last lines of the log, as written above"
}
```

| field | max | notes |
| --- | --- | --- |
| `app` | 200 | the catalog id |
| `appVersion` | 200 | the version of the app the report is about |
| `hubVersion` | 200 | the shell's own version |
| `os` | 200 | the platform and its build, never the machine name |
| `kind` | 200 | `log` when nothing is said |
| `summary` | 2000 | plain text, one line |
| `log` | 24000 | the tail of the log |

The whole body is at most 64 KB.

## What the worker answers

`200 {"ok":true,"number":N,"url":"..."}` when it was taken.
`400` `bad_json`, `unreadable`, or `empty` when there is neither a summary nor a log.
`401 bad_key` when `x-report-key` is not the key the worker holds.
`413 too_large` above 64 KB. `429` `slow_down`, `daily_limit` or `closed_for_today` when a limit
was reached. `503 not_configured` when the worker's own secrets are missing.

## The key is not a secret, by his decision

The key a report carries (`x-report-key`) is a spam filter, not a credential. It was compiled into
the apps for a long time and it is in this repository's history, so anyone who reads the history
has it. Rotating it was considered on 2026-12-07 and deliberately deferred: he does not want
another step on his side, and what actually protects the log repository is the worker's own caps
and rate limits. Do not "discover" this as a bug and rotate it on your own.

## Privacy, which is part of the contract

A report carries no account name, no file names, no project names and nothing about the person's
work. Both shells scrub with the same rule before posting: `NAME\user` becomes `<pc>\<user>` for a
machine name, an upper-case domain is left alone, and registry hives are never touched. The
hardware block a report can carry is the one the settings page shows, and nothing more.
