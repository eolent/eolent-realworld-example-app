#!/usr/bin/env bash
# Builds the public site (site/) for the API address $SITE_API_URL (default http://localhost:8000/api) and serves it on http://localhost:3000 in the background.
# Idempotent: a site that already runs is stopped first, so the new build (maybe for another API address) is the one served. Pid and log in .dev/.
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
mkdir -p .dev
bash dev/site-down.sh >/dev/null 2>&1 || true
api="${SITE_API_URL:-http://localhost:8000/api}"
cd site
[[ -d node_modules ]] || npm ci --no-audit --no-fund >"$root/.dev/site-install.log" 2>&1
VITE_API_URL="$api" npm run build >"$root/.dev/site-build.log" 2>&1 || { cat "$root/.dev/site-build.log"; exit 1; }
nohup npx vite preview --port 3000 --strictPort >"$root/.dev/site.log" 2>&1 &
echo $! >"$root/.dev/site.pid"
for _ in $(seq 1 60); do
  if curl -fsS http://localhost:3000/ >/dev/null 2>&1; then
    echo "The site answers on http://localhost:3000 (API: $api)."
    exit 0
  fi
  sleep 0.5
done
echo "The site did not answer; its log:"; tail -n 40 "$root/.dev/site.log"
exit 1
