# Paths that used to fail without a word

Contract: `hub.silent.v1`. One line per path that could fail while nothing was written anywhere.
Each line names the behaviour, not a file, so a shell with a different layout can be measured
against it. `Writes` is what the Mac shell now writes to `~/Documents/Instinct Logs/hub.log`
(`yyyy-MM-dd HH:mm:ss [LEVEL] message`), or where it goes when the log itself is the thing that
failed.

| # | Area | What can fail | Writes now |
| --- | --- | --- | --- |
| 1 | Log | The log folder cannot be created | system log: `MatboHub log: the log folder could not be made: <error>` |
| 2 | Log | A log line cannot be written | system log: `MatboHub log: a line could not be written: <error>` |
| 3 | Bridge | A message arrives that is neither a dictionary nor JSON | `ERROR bridge: a message arrived that is not a request` |
| 4 | Bridge | A request carries an id but no method | `WARN bridge: a request arrived with no method, answering it rather than leaving the page waiting`, and the page is answered `{id, error}` |
| 5 | Bridge | An answer cannot be JSON-encoded | `ERROR bridge: an answer could not be encoded <keys>` |
| 6 | Bridge | The page cannot evaluate an answer | `ERROR bridge: the page could not take an answer :: <error>` (plus the system log) |
| 7 | Startup | The app support folder cannot be prepared | `ERROR the app support folder could not be prepared, installs will fail :: <error>` |
| 8 | Catalog | The bundled catalog is missing or unreadable | `INFO catalog.json missing or unreadable` |
| 9 | Releases | The check fails for one repository | `WARN check failed for <repo>: <error>` |
| 10 | Releases | A release carries no asset this platform can install | `WARN no Mac asset in <tag>: <asset names it did have>` |
| 11 | Releases | An app has no installable release at all | `INFO no installable Mac release for <id> among <n> releases from <repo>` |
| 12 | Releases | The version chosen for an app | `INFO latest <id> = <version> (<asset name>)` |
| 13 | Install | A bundle is on disk but its Info.plist cannot be read | `WARN the bundle for <name> is on disk but its Info.plist could not be read` |
| 14 | Install | The install fails | `ERROR install failed <name>: <error>` and one automatic report |
| 15 | Install | The rollback fails | `ERROR rollback failed <name>: <error>` and one automatic report |
| 16 | Install | Removing the bundle fails | `ERROR remove failed <name>: <error>` |
| 17 | Transfer | The download fails | `ERROR download failed <id>: <error>` and the page gets `update:result {ok:false}` |
| 18 | Report | The copy on disk cannot be written | `ERROR report: the copy on disk could not be written :: <error>`, and no path is returned |
| 19 | Report | The server refuses or cannot be reached | `WARN Report: the server answered <status> <body>` or `WARN Report: the server could not be reached` |
| 20 | Report | The build carries no report key | `WARN Report: this build has no report key, so nothing was uploaded` |
| 21 | Auto report | The state file cannot be read | `WARN Auto report: the state file could not be read, starting from nothing` |
| 22 | Auto report | The state file cannot be saved | `ERROR Auto report: the state could not be saved, a report may be lost :: <error>` |
| 23 | Auto report | Automatic sending is switched off | `INFO Auto report: switched off in settings, nothing sent` |
| 24 | Auto report | The daily cap is reached | `WARN Auto report: <n> reports today already, this one stays unsent` |
| 25 | Auto report | The distinct-failure cap is reached | `WARN Auto report: already <n> different failures on this machine, not sending another` |
| 26 | Auto report | The server asked to slow down | `INFO Auto report: the server asked to wait, nothing sent yet` |

## The rule behind the list

A shell that fails quietly is worse than one that crashes: a blank window with an empty log cost
a day of guessing. If a path can fail, it writes a line. If the log itself is what failed, it
writes to the system log, which is the one place a crash report still carries it.
