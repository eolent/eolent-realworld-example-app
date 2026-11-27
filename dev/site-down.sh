#!/usr/bin/env bash
# Stops what dev/site-up.sh started (the server of the built site). Idempotent.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
STATE="$ROOT/.dev"

if [[ -f "$STATE/site.pid" ]]; then
  PID="$(cat "$STATE/site.pid")"
  if kill -0 "$PID" 2>/dev/null; then
    kill "$PID" 2>/dev/null || true
    for _ in $(seq 1 20); do kill -0 "$PID" 2>/dev/null || break; sleep 0.25; done
    kill -9 "$PID" 2>/dev/null || true
  fi
  rm -f "$STATE/site.pid" "$STATE/site.stamp"
fi
echo "The site is down"
