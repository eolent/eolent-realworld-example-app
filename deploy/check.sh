#!/usr/bin/env bash
# The check of the Compose stack: builds and starts deploy/compose.yaml from scratch (its own project, its own volumes) with throwaway secrets it generates, waits until it answers, runs the RealWorld Hurl
# suite against it, then stops it and removes its volumes, also when something failed. Exit status 0 only when the stack came up and every Hurl file passed.
#
#   bash deploy/check.sh            (from anywhere; needs docker with compose, curl, openssl, and `oracle` or `hurl`)
#
# Ports (127.0.0.1 only): the site and /api on CHECK_HTTP_PORT (18080), the admin on CHECK_ADMIN_PORT (18081), 443 of Caddy on CHECK_HTTPS_PORT (18443). dev/up.sh uses 8000 and 54329, so both run at once.
# The Hurl suite: `HOST=<address> oracle --running` when the harness's `oracle` is on the PATH; otherwise `hurl --test` over the files in HURL_DIR (the specs/api/hurl folder of the RealWorld commit).
# The Eolent packages: from NUGET_FEED when set, otherwise from deploy/nuget-feed when it holds .nupkg files, otherwise a folder this script fills from the local NuGet cache (~/.nuget/packages/eolent.*).
# It writes only deploy/.check/ (the generated environment file and the package folder), which it removes at the end, and the Docker project `realworld-check` (images tagged `check` are kept as a cache).
set -euo pipefail

DEPLOY="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
WORK="$DEPLOY/.check"
PROJECT="${CHECK_PROJECT:-realworld-check}"
HTTP_PORT="${CHECK_HTTP_PORT:-18080}"
HTTPS_PORT="${CHECK_HTTPS_PORT:-18443}"
ADMIN_PORT="${CHECK_ADMIN_PORT:-18081}"
SITE="http://127.0.0.1:$HTTP_PORT"
ADMIN="http://127.0.0.1:$ADMIN_PORT"
ENV_FILE="$WORK/check.env"

say() { printf '\n== %s\n' "$*"; }
dc() { docker compose -p "$PROJECT" -f "$DEPLOY/compose.yaml" --env-file "$ENV_FILE" "$@"; }

cleanup() {
  local code=$?
  say "Stopping the stack and removing its volumes"
  if [[ -f "$ENV_FILE" ]]; then
    if [[ $code -ne 0 ]]; then dc logs --no-color --tail 40 migrate host caddy 2>/dev/null || true; fi
    dc down -v --remove-orphans >/dev/null 2>&1 || true
  fi
  rm -rf "$WORK"
  if [[ $code -eq 0 ]]; then say "PASS"; else say "FAIL ($code)"; fi
  exit $code
}
trap cleanup EXIT
trap 'exit 130' INT TERM

rm -rf "$WORK"
mkdir -p "$WORK"
chmod 700 "$WORK"

# --- the Eolent packages ---------------------------------------------------------------------------------------------
if [[ -n "${NUGET_FEED:-}" ]]; then
  feed="$NUGET_FEED"
elif compgen -G "$DEPLOY/nuget-feed/*.nupkg" >/dev/null; then
  feed="$DEPLOY/nuget-feed"
else
  feed="$WORK/feed"
  mkdir -p "$feed"
  cache="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
  find "$cache" -path '*/eolent.*' -name '*.nupkg' -exec cp {} "$feed/" \; 2>/dev/null || true
  echo "Eolent packages from the local NuGet cache: $(find "$feed" -name '*.nupkg' | wc -l | tr -d ' ')"
fi

# --- the environment: deploy/.env.example, filled with throwaway secrets ----------------------------------------------
say "Generating throwaway secrets into $ENV_FILE"
set_var() { # name value: replaces the line `NAME=` or `#NAME=` of the example, or appends one
  local name="$1" value="$2"
  if grep -Eq "^#?$name=" "$ENV_FILE"; then
    sed -i.bak -E "s|^#?$name=.*|$name=$value|" "$ENV_FILE" && rm -f "$ENV_FILE.bak"
  else
    echo "$name=$value" >>"$ENV_FILE"
  fi
}
cp "$DEPLOY/.env.example" "$ENV_FILE"
chmod 600 "$ENV_FILE"
set_var COMPOSE_PROFILES web
set_var SITE_ADDRESS :80
set_var ADMIN_ADDRESS :8081
set_var PUBLISH_IP 127.0.0.1
set_var HTTP_PORT "$HTTP_PORT"
set_var HTTPS_PORT "$HTTPS_PORT"
set_var ADMIN_PORT "$ADMIN_PORT"
set_var APP_VERSION check
set_var NUGET_FEED "$feed"
set_var POSTGRES_PASSWORD "$(openssl rand -hex 24)"
set_var CONDUIT_SIGNING_KEY "$(openssl rand -hex 32)"
set_var CONDUIT_MODERATOR_USERNAME check-moderator
set_var CONDUIT_MODERATOR_EMAIL check-moderator@conduit.invalid
set_var CONDUIT_MODERATOR_PASSWORD "$(openssl rand -hex 16)"

say "docker compose config"
dc config -q
# The stack refuses to start without each secret: compose stops at the configuration, before any container.
for secret in POSTGRES_PASSWORD CONDUIT_SIGNING_KEY CONDUIT_MODERATOR_EMAIL CONDUIT_MODERATOR_PASSWORD; do
  grep -v "^$secret=" "$ENV_FILE" >"$WORK/missing.env"
  if docker compose -p "$PROJECT" -f "$DEPLOY/compose.yaml" --env-file "$WORK/missing.env" config -q >/dev/null 2>&1; then
    echo "compose accepted an environment without $secret" >&2
    exit 1
  fi
done
rm -f "$WORK/missing.env"
echo "compose refuses an environment without any one of the secrets"

# --- from scratch -----------------------------------------------------------------------------------------------------
say "Building and starting the stack (project $PROJECT)"
dc down -v --remove-orphans >/dev/null 2>&1 || true
dc up -d --build --wait --wait-timeout "${CHECK_START_TIMEOUT:-300}"

say "Waiting until it answers on $SITE"
answers() { [[ "$(curl -s -o /dev/null -w '%{http_code}' "$1")" == "$2" ]]; }
for _ in $(seq 1 120); do
  answers "$SITE/api/tags" 200 && break
  sleep 1
done
answers "$SITE/api/tags" 200 || { echo "The stack does not answer on $SITE/api/tags" >&2; exit 1; }

# What one address serves: the site (also on a deep link), the RealWorld surface, the native API; /health is not routed. The admin answers on its own address.
expect() { # url status what
  local got; got="$(curl -s -o /dev/null -w '%{http_code}' "$1")"
  [[ "$got" == "$2" ]] || { echo "$3: $1 answered $got, expected $2" >&2; exit 1; }
  echo "ok  $3"
}
expect "$SITE/" 200 "the site"
expect "$SITE/article/no-such-article" 200 "a deep link of the site"
curl -s "$SITE/" | grep -q '<title>Conduit</title>' || { echo "the site's index is not Conduit" >&2; exit 1; }
expect "$SITE/api/user" 401 "the RealWorld surface without a token"
expect "$SITE/api/v1/me/access" 401 "the native API without a token"
expect "$SITE/health/ready" 404 "/health is not public"
expect "$ADMIN/" 200 "the admin"
expect "$ADMIN/api/tags" 200 "/api on the admin's address"
dc exec -T host wget -qO- http://localhost:8080/health/ready | grep -q '"ready"' || { echo "the host is not ready" >&2; exit 1; }
echo "ok  the host is ready (Production, migrations applied)"

# --- the Hurl suite ---------------------------------------------------------------------------------------------------
say "The Hurl suite against $SITE"
if command -v oracle >/dev/null 2>&1; then
  HOST="$SITE" oracle --running
else
  : "${HURL_DIR:?neither oracle nor HURL_DIR (the specs/api/hurl folder of the RealWorld commit) is available}"
  hurl --test --jobs 1 --variable "host=$SITE" --variable "uid=$(date +%s)$$" "$HURL_DIR"/*.hurl
fi
