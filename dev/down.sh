#!/usr/bin/env bash
# Stops what dev/up.sh started: the host and the PostgreSQL container (kept, with its data, for the next up). Idempotent.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
STATE="$ROOT/.dev"
CONTAINER="${REALWORLD_PG_CONTAINER:-realworld-postgres}"

if [[ -f "$STATE/host.pid" ]]; then
  PID="$(cat "$STATE/host.pid")"
  if kill -0 "$PID" 2>/dev/null; then
    kill "$PID" 2>/dev/null || true
    for _ in $(seq 1 20); do kill -0 "$PID" 2>/dev/null || break; sleep 0.5; done
    kill -9 "$PID" 2>/dev/null || true
  fi
  rm -f "$STATE/host.pid"
fi

if [[ "$(docker inspect -f '{{.State.Running}}' "$CONTAINER" 2>/dev/null || true)" == "true" ]]; then
  docker stop "$CONTAINER" >/dev/null
fi
echo "RealWorld is down"
