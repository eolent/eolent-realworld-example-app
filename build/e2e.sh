#!/usr/bin/env bash
# The oracle of the public site: starts the application (dev/up.sh) and the built site (dev/site-up.sh), seeds the cross-user fixtures (dev/seed.sh, if there is one), runs the Playwright files of the
# pinned RealWorld commit against http://localhost:3000, stops everything, and records the result.
# Usage: e2e [--running] [--app <folder>] [name ...]   (name: a spec file without .spec.ts, e.g. auth navigation; none: the stage's files)
# Environment: ORACLE_APP (the application folder, default: the current folder), E2E_FILES (the stage's files), ORACLE_LOG (a jsonl file), RW_INPUTS (the folder with specs/e2e), RW_CACHE (the repository's .cache)
# The suite runs in TEST_MODE=spa: the browser calls the API itself (API_BASE, http://localhost:8000/api); its cross-user scenarios use the account `johndoe` that dev/seed.sh makes through the public API.
set -uo pipefail
here="$(cd "$(dirname "$(readlink "$0" || echo "$0")")/.." && pwd)"
cache="${RW_CACHE:-$here/.cache}"
running=0
app="${ORACLE_APP:-$PWD}"
names=()
while [[ $# -gt 0 ]]; do
  case "$1" in
    --running) running=1 ;;
    --app) app="$2"; shift ;;
    *) names+=("$1") ;;
  esac
  shift
done
if [[ ${#names[@]} -eq 0 ]]; then read -r -a names <<< "${E2E_FILES:-}"; fi
[[ ${#names[@]} -gt 0 ]] || { echo "e2e: no spec files named and E2E_FILES is empty"; exit 2; }

# Playwright and its browser, once, in the cache of this repository
pw="$cache/e2e"
if [[ ! -x "$pw/node_modules/.bin/playwright" ]]; then
  mkdir -p "$pw"
  (cd "$pw" && printf '{ "name": "rw-e2e", "private": true }\n' > package.json && npm install --no-audit --no-fund --save-exact @playwright/test@1.65.1 >/dev/null 2>&1 && npx playwright install chromium >/dev/null 2>&1) || { echo "e2e: could not install Playwright"; exit 2; }
fi

run="$(mktemp -d)"
cp -R "${RW_INPUTS:?RW_INPUTS is not set}/specs/e2e" "$run/e2e"
ln -s "$pw/node_modules" "$run/node_modules"
cat > "$run/playwright.config.ts" <<'CONFIG'
import { defineConfig } from '@playwright/test';
import { baseConfig } from './e2e/playwright.base';
export default defineConfig({
  ...baseConfig,
  reporter: [['list']],
  use: {
    ...baseConfig.use,
    baseURL: 'http://localhost:3000',
    // two spec files mock https://api.realworld.show/api: the name is mapped to the local proxy, which forwards to the application
    ignoreHTTPSErrors: true,
    launchOptions: { args: ['--host-resolver-rules=MAP api.realworld.show 127.0.0.1:8443'] },
  },
});
CONFIG
export TEST_MODE=spa API_BASE="http://localhost:8000/api"
# the site is built to call the address that the two mocking spec files intercept; the local proxy answers it
export SITE_API_URL="https://api.realworld.show/api"
openssl req -x509 -newkey rsa:2048 -nodes -keyout "$run/key.pem" -out "$run/cert.pem" -days 1 -subj "/CN=api.realworld.show" -addext "subjectAltName=DNS:api.realworld.show" >/dev/null 2>&1
node "$here/agent/lib/api-proxy.mjs" "$run/key.pem" "$run/cert.pem" 8443 8000 >"$run/proxy.log" 2>&1 &
proxy=$!
trap 'kill $proxy 2>/dev/null' EXIT

start=$(date +%s)
status=""
if [[ $running -eq 0 ]]; then
  (cd "$app" && bash dev/up.sh) || status=startup-failed
  if [[ -z "$status" && -f "$app/dev/site-up.sh" ]]; then (cd "$app" && bash dev/site-up.sh) || status=startup-failed; fi
fi
if [[ -z "$status" && -f "$app/dev/seed.sh" ]]; then (cd "$app" && bash dev/seed.sh) || status=seed-failed; fi
out="$run/out.txt"
if [[ -z "$status" ]]; then
  specs=(); for n in "${names[@]}"; do specs+=("e2e/${n%.spec.ts}.spec.ts"); done
  (cd "$run" && "$pw/node_modules/.bin/playwright" test "${specs[@]}" >"$out" 2>&1)
  code=$?
  status=$([[ $code -eq 0 ]] && echo green || echo red)
  tail -n 60 "$out"
else
  : > "$out"
fi
if [[ $running -eq 0 ]]; then
  [[ -f "$app/dev/site-down.sh" ]] && (cd "$app" && bash dev/site-down.sh) >/dev/null 2>&1
  (cd "$app" && bash dev/down.sh) >/dev/null 2>&1
fi
if [[ -n "${ORACLE_LOG:-}" ]]; then
  python3 - "$ORACLE_LOG" "$status" "$start" "$out" "${names[*]}" <<'PY'
import json, re, sys, time
log, status, start, out, names = sys.argv[1:6]
text = open(out, errors="replace").read()
rec = {"at": time.strftime("%Y-%m-%dT%H:%M:%S%z"), "suite": "e2e", "files": names.split(), "status": status, "seconds": int(time.time()) - int(start)}
for key in ("passed", "failed", "skipped", "flaky"):
    m = re.search(r"(\d+) " + key, text)
    if m: rec[key] = int(m[1])
open(log, "a").write(json.dumps(rec) + "\n")
PY
fi
rm -rf "$run"
[[ "$status" == green ]]
