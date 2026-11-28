#!/usr/bin/env bash
# Stops what dev/up.sh started: the host and the PostgreSQL container (with its data). Idempotent.
set -uo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
if [[ -f .dev/host.pid ]]; then
  pid="$(cat .dev/host.pid)"
  if kill -0 "$pid" 2>/dev/null; then
    kill "$pid" 2>/dev/null
    for _ in $(seq 1 20); do kill -0 "$pid" 2>/dev/null || break; sleep 0.5; done
    kill -9 "$pid" 2>/dev/null
  fi
  rm -f .dev/host.pid
fi
docker rm -f -v realworld-dev-postgres >/dev/null 2>&1
exit 0
