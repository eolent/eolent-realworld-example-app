#!/usr/bin/env bash
# Builds the public site (site/) for the API address in SITE_API_URL (default http://localhost:8000/api) and serves it on http://localhost:3000 in the background (vite preview: the built files, and
# index.html for any other path, so deep links and refreshes work). Idempotent: when the site already runs, built from the same sources for the same address, it is left running; otherwise it is rebuilt
# and restarted. It writes only inside the application folder (site/node_modules, .dev/site-dist, .dev/site.*).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
STATE="$ROOT/.dev"
SITE="$ROOT/site"
PORT="${SITE_PORT:-3000}"
API_URL="${SITE_API_URL:-http://localhost:8000/api}"
mkdir -p "$STATE"

answers() { curl -fsS -o /dev/null "http://localhost:$PORT/" 2>/dev/null; }
running() { [[ -f "$STATE/site.pid" ]] && kill -0 "$(cat "$STATE/site.pid")" 2>/dev/null; }

cd "$SITE"
# What the build depends on: the sources, the lock file and the address.
stamp="$( { echo "$API_URL"; cat package-lock.json index.html vite.config.ts; find src public -type f ! -name '*.test.*' -print0 | sort -z | xargs -0 cat; } | shasum -a 256 | cut -d' ' -f1)"

if running && answers && [[ -f "$STATE/site.stamp" && "$(cat "$STATE/site.stamp")" == "$stamp" ]]; then
  echo "The site is already up on http://localhost:$PORT (API $API_URL)"
  exit 0
fi

if [[ ! -d node_modules || package-lock.json -nt node_modules/.package-lock.json ]]; then
  npm ci --no-audit --no-fund >"$STATE/site-install.log" 2>&1 || { cat "$STATE/site-install.log" >&2; exit 1; }
fi
# The served build has its own folder (.dev/site-dist), so a `npm run build` by hand in site/ never changes what runs.
OUT="$STATE/site-dist"
{ npx tsc --noEmit && VITE_API_URL="$API_URL" node node_modules/vite/bin/vite.js build --outDir "$OUT" --emptyOutDir; } >"$STATE/site-build.log" 2>&1 || { cat "$STATE/site-build.log" >&2; exit 1; }

if running; then
  kill "$(cat "$STATE/site.pid")" 2>/dev/null || true
  for _ in $(seq 1 20); do running || break; sleep 0.25; done
fi
rm -f "$STATE/site.pid"
nohup node node_modules/vite/bin/vite.js preview --outDir "$OUT" --host localhost --port "$PORT" --strictPort >"$STATE/site.log" 2>&1 &
echo $! >"$STATE/site.pid"

for _ in $(seq 1 60); do
  if answers; then
    echo "$stamp" >"$STATE/site.stamp"
    echo "The site is up on http://localhost:$PORT (API $API_URL)"
    exit 0
  fi
  if ! running; then
    echo "The site server stopped; its log:" >&2
    tail -30 "$STATE/site.log" >&2
    exit 1
  fi
  sleep 0.25
done
echo "The site did not answer on http://localhost:$PORT; its log is $STATE/site.log" >&2
exit 1
