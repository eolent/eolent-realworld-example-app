#!/usr/bin/env bash
# Builds and starts the Compose stack from scratch with throwaway secrets, waits until it answers, runs the 13 Hurl files of the RealWorld API suite against it, then stops it and
# removes its volumes, also when something failed. It uses its own project name and ports (18088 and 18089), so it runs beside dev/up.sh (8000, 54329).
# The Hurl files: the harness's `oracle` when it is on the PATH (HOST=<address> oracle --running); otherwise `hurl --test` over $HURL_DIR (the specs/api/hurl folder of RealWorld).
set -uo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
cd "$here"
project="realworld-check"
port="${CHECK_HTTP_PORT:-18088}"
admin="${CHECK_ADMIN_PORT:-18089}"
env_file="$here/.env.check"
compose=(docker compose -p "$project" --env-file "$env_file" -f "$here/compose.yaml")

cleanup() {
  "${compose[@]}" down -v --remove-orphans >/dev/null 2>&1
  rm -f "$env_file"
}
trap cleanup EXIT

# Throwaway secrets, generated for this run only, in a file that is not committed and is removed at the end.
umask 077
cat >"$env_file" <<ENV
POSTGRES_PASSWORD=$(openssl rand -hex 24)
JWT_SIGNING_KEY=$(openssl rand -base64 48 | tr -d '\n')
MODERATOR_PASSWORD=$(openssl rand -hex 16)
HTTP_PORT=$port
ADMIN_PORT=$admin
SITE_ADDRESS=:80
ENV

echo "check: docker compose config"
"${compose[@]}" config >/dev/null || { echo "check: the compose file does not validate"; exit 1; }
"${compose[@]}" down -v --remove-orphans >/dev/null 2>&1
echo "check: building and starting the stack (project $project, http://localhost:$port)"
"${compose[@]}" up -d --build --wait --wait-timeout 600 || { echo "check: the stack did not start"; "${compose[@]}" ps; "${compose[@]}" logs --tail 80; exit 1; }

for _ in $(seq 1 120); do
  if [[ "$(curl -s -o /dev/null -w '%{http_code}' "http://localhost:$port/api/tags")" == 200 ]]; then break; fi
  sleep 1
done
code_site=$(curl -s -o /dev/null -w '%{http_code}' "http://localhost:$port/")
code_admin=$(curl -s -o /dev/null -w '%{http_code}' "http://localhost:$admin/")
code_api=$(curl -s -o /dev/null -w '%{http_code}' "http://localhost:$port/api/tags")
echo "check: site $code_site, admin $code_admin, /api/tags $code_api"
if [[ "$code_site" != 200 || "$code_admin" != 200 || "$code_api" != 200 ]]; then
  "${compose[@]}" logs --tail 80
  exit 1
fi

if command -v oracle >/dev/null 2>&1; then
  HOST="http://localhost:$port" oracle --running
else
  hurl_dir="${HURL_DIR:-${RW_INPUTS:+$RW_INPUTS/specs/api/hurl}}"
  [[ -n "$hurl_dir" && -d "$hurl_dir" ]] || { echo "check: set HURL_DIR to the specs/api/hurl folder of RealWorld (or put oracle on the PATH)"; exit 1; }
  hurl --test --jobs 1 --variable "host=http://localhost:$port" --variable "uid=$(date +%s)$$" "$hurl_dir"/*.hurl
fi
status=$?
echo "check: the Hurl suite against the stack: $([[ $status -eq 0 ]] && echo green || echo red)"
exit $status
