#!/usr/bin/env bash
# Deploy the MatboHub log Worker with the Cloudflare API.
#
#   ./deploy-api.sh <cf-token-file> <github-token-file>
#
# Neither token is ever printed. Only the API's own response bodies are shown,
# with anything that looks like a token stripped out.
set -euo pipefail

CF_TOKEN_FILE="${1:?path to a file holding the Cloudflare API token}"
GH_TOKEN_FILE="${2:?path to a file holding the GitHub token for matbo-hub-logs}"

SCRIPT_NAME="matbo-hub-logs"
WORKER_JS="$(dirname "$0")/worker.mjs"   # the live Worker; matbo-hub-logs-worker.js is the legacy one
# The key the apps send in x-report-key. It is not written here: it is a credential, and this
# repository is public. Pass it in the environment, from the same value the repository's
# REPORT_KEY Actions secret holds, so the worker and the builds can never disagree:
#   REPORT_KEY=... ./deploy-api.sh <cf-token-file> <github-token-file>
REPORT_KEY="${REPORT_KEY:?set REPORT_KEY in the environment before deploying}"
COMPAT_DATE="2026-01-01"
API="https://api.cloudflare.com/client/v4"

[ -r "$CF_TOKEN_FILE" ] || { echo "cannot read $CF_TOKEN_FILE" >&2; exit 1; }
[ -r "$GH_TOKEN_FILE" ] || { echo "cannot read $GH_TOKEN_FILE" >&2; exit 1; }
[ -r "$WORKER_JS" ]     || { echo "cannot read $WORKER_JS" >&2; exit 1; }

cf() {  # cf <method> <path> [curl args...]
  local method="$1" path="$2"; shift 2
  curl -sS --max-time 60 -X "$method" \
    -H "Authorization: Bearer $(cat "$CF_TOKEN_FILE")" \
    "$@" "$API$path"
}

# 1. Account id, straight from the token itself.
ACCOUNTS="$(cf GET /accounts)"
ACCOUNT_ID="$(printf '%s' "$ACCOUNTS" | jq -r 'if .success then (.result[0].id // "") else "" end')"
if [ -z "$ACCOUNT_ID" ]; then
  echo "FAILED to read an account from the token:" >&2
  printf '%s\n' "$ACCOUNTS" | jq -c '{success, errors}' >&2
  exit 1
fi
echo "account: $ACCOUNT_ID  ($(printf '%s' "$ACCOUNTS" | jq -r '.result[0].name // "?"'))"

# 2. Upload the module. Module syntax needs multipart with a metadata part.
#    The file part must also carry filename=worker.js: Cloudflare keys the module
#    map by that filename, not by the part name, and answers 10021 without it.
META="$(mktemp)"
jq -n --arg d "$COMPAT_DATE" '{main_module:"worker.js", compatibility_date:$d}' > "$META"
UP="$(cf PUT "/accounts/$ACCOUNT_ID/workers/scripts/$SCRIPT_NAME" \
  -F "metadata=@$META;type=application/json" \
  -F "worker.js=@$WORKER_JS;filename=worker.js;type=application/javascript+module")"
rm -f "$META"
printf '%s\n' "$UP" | jq -c '{success, errors, id: .result.id}'
printf '%s' "$UP" | jq -e '.success' >/dev/null || { echo "upload failed" >&2; exit 1; }

# 3. The two secrets the Worker reads. Encrypted at rest by Cloudflare.
set_secret() {
  local name="$1" value="$2" tmp
  tmp="$(mktemp)"
  jq -n --arg n "$name" --arg t "$value" '{name:$n, text:$t, type:"secret_text"}' > "$tmp"
  cf PUT "/accounts/$ACCOUNT_ID/workers/scripts/$SCRIPT_NAME/secrets" \
     -H 'Content-Type: application/json' --data-binary "@$tmp" \
   | jq -c --arg n "$name" '{secret: $n, success, errors}'
  rm -f "$tmp"
}
# Only the legacy Worker (matbo-hub-logs-worker.js) reads GITHUB_TOKEN; worker.mjs ignores it.
set_secret GITHUB_TOKEN "$(cat "$GH_TOKEN_FILE")"
set_secret REPORT_KEY "$REPORT_KEY"

# 4. Make sure the workers.dev route is on for this script.
SUB="$(cf GET "/accounts/$ACCOUNT_ID/workers/scripts/$SCRIPT_NAME/subdomain")"
if [ "$(printf '%s' "$SUB" | jq -r '.result.enabled // false')" != "true" ]; then
  cf POST "/accounts/$ACCOUNT_ID/workers/scripts/$SCRIPT_NAME/subdomain" \
     -H 'Content-Type: application/json' \
     --data '{"enabled":true,"previews_enabled":false}' | jq -c '{success, result}'
fi

# 5. The address. The upload answer carries it; fall back to the script, then
#    to the account's workers.dev name, and claim a name only if there is none.
URL="$(printf '%s' "$UP" | jq -r '.result.subdomain.url // ""')"
if [ -z "$URL" ]; then
  SCRIPT="$(cf GET "/accounts/$ACCOUNT_ID/workers/scripts/$SCRIPT_NAME")"
  URL="$(printf '%s' "$SCRIPT" | jq -r '.result.subdomain.url // ""')"
fi
if [ -z "$URL" ]; then
  ZONE="$(cf GET "/accounts/$ACCOUNT_ID/workers/subdomain")"
  DEV="$(printf '%s' "$ZONE" | jq -r '.result.subdomain // ""')"
  if [ -z "$DEV" ]; then
    echo "no workers.dev name on the account yet, claiming one" >&2
    CLAIM="$(cf PUT "/accounts/$ACCOUNT_ID/workers/subdomain" \
      -H 'Content-Type: application/json' --data '{"subdomain":"magdy111"}')"
    DEV="$(printf '%s' "$CLAIM" | jq -r '.result.subdomain // ""')"
    printf '%s' "$CLAIM" | jq -e '.success' >/dev/null || {
      echo "could not claim a workers.dev name:" >&2
      printf '%s\n' "$CLAIM" | jq -c '{success, errors}' >&2
      exit 1
    }
  fi
  URL="https://$SCRIPT_NAME.$DEV.workers.dev"
fi
echo "url: $URL"

# 6. Alive check. The Worker answers 405 to GET, which is what we want.
sleep 3
curl -sS --max-time 20 -o /tmp/alive.json -w 'alive: http %{http_code}\n' "$URL"
head -c 200 /tmp/alive.json; echo
