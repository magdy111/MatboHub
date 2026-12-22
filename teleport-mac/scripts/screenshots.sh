#!/usr/bin/env bash
# صور حقيقية من التطبيق الشغّال (مش رندر): يفتح التطبيق ببيانات تجريبية ويصوّر نوافذه.
set -euo pipefail
cd "$(dirname "$0")/.."

mkdir -p dist/screens
rm -f dist/screens/*.png 2>/dev/null || true

"dist/Teleport.app/Contents/MacOS/Teleport" --demo --screenshot "$PWD/dist/screens" &
PID=$!

for _ in $(seq 1 30); do
  if ls dist/screens/*.png >/dev/null 2>&1; then break; fi
  sleep 1
done

sleep 1
kill "$PID" 2>/dev/null || true

ls -la dist/screens
