#!/usr/bin/env bash
# Stops the site that dev/site-up.sh started. Idempotent.
set -uo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
if [[ -f "$root/.dev/site.pid" ]]; then
  pid="$(cat "$root/.dev/site.pid")"
  pkill -P "$pid" 2>/dev/null
  kill "$pid" 2>/dev/null
  rm -f "$root/.dev/site.pid"
fi
# A preview server left from an earlier run (its pid file lost) still holds the port.
lsof -ti tcp:3000 -sTCP:LISTEN 2>/dev/null | while read -r p; do
  if ps -o command= -p "$p" | grep -q "vite"; then kill "$p" 2>/dev/null; fi
done
exit 0
