# matbo-hub-logs Worker

Receives MatboHub error reports (POST, JSON {app, appVersion, hubVersion, os, kind, summary, log}).
Live at https://matbo-hub-logs.magdy-matbouly.workers.dev (workers.dev route only, no DNS).
Storage: SQLite Durable Object `Store` (tables reports, counters). Reports kept 90 days.
Limits are Worker variables DEVICE_DAILY (50) and IP_DAILY (500): change them in the dashboard, no release needed.
Deployed through the Cloudflare API with a Workers-scripts-only token; migrations: v1 create, v2 delete (wipe selftest data), v3 create.
`wrangler deploy` with this wrangler.toml would redeploy it; set the REPORT_KEY secret first.

## Files here

- `worker.mjs` - the Worker that runs now. Reports are stored in the Durable Object; nothing opens an issue.
- `wrangler.toml` - its configuration. `REPORT_KEY` is a Worker secret and is not in this file.
- `matbo-hub-logs-worker.js` - the legacy Worker, kept as it was. It is the one that created GitHub issues and it is still what an older deployment runs. New work goes in `worker.mjs`; do not delete it.
- `deploy-api.sh` - deploys `worker.mjs` through the Cloudflare API and sets the `REPORT_KEY` secret.

The report key in `deploy-api.sh` (and in the apps' own sources) is a public filter key, not a secret: it ships inside every copy of the app, so it only keeps stray traffic out, and the Worker's own limits are the real protection. The only real secrets are the two tokens the deploy script reads from files; `REPORT_KEY` is stored as a Worker secret so it is not in `wrangler.toml`, not because its value is confidential. Rotating it is deferred by the owner's choice: it is a spam filter, so a rotation would only mean one more step from him and no real gain.
