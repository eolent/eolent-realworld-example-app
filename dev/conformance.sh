#!/usr/bin/env bash
# Runs the Eolent conformance suite ($EOLENT_CONFORMANCE/tests) against /api/v1 of the RealWorld that dev/up.sh started. It starts nothing itself.
# The callers' tokens come from the host's development helper (--dev-principals): it runs only in Development with the development signing key, creates tenant B and
# its moderator once (the fixtures need two tenants) and prints the tokens, which go into this process's environment only (never into a file).
# Usage: EOLENT_CONFORMANCE=<folder of the suite> dev/conformance.sh [extra node --test arguments]
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PORT="${REALWORLD_PORT:-8000}"
PG_PORT="${REALWORLD_PG_PORT:-54329}"
FIXTURES="$ROOT/dev/conformance/fixtures.json"
: "${EOLENT_CONFORMANCE:?set EOLENT_CONFORMANCE to the folder of the Eolent conformance suite}"

curl -fsS "http://localhost:$PORT/health/ready" >/dev/null 2>&1 || { echo "RealWorld does not answer on http://localhost:$PORT: run dev/up.sh first" >&2; exit 1; }
DLL="$ROOT/src/RealWorld.Host/bin/Debug/net10.0/RealWorld.Host.dll"
[[ -f "$DLL" ]] || { echo "The host is not built: run dev/up.sh first" >&2; exit 1; }

export APP_CONNECTION="${APP_CONNECTION:-Host=localhost;Port=$PG_PORT;Username=postgres;Password=postgres;Database=realworld}"
export ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Development}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 Logging__LogLevel__Default=Warning

TENANT_B="$(node -e 'console.log(JSON.parse(require("fs").readFileSync(process.argv[1], "utf8")).tenants.b.id)' "$FIXTURES")"
OUT="$(cd "$ROOT/src/RealWorld.Host" && dotnet "$DLL" "--dev-principals=$TENANT_B")" || { echo "The development helper refused or failed (see above)" >&2; exit 1; }
while IFS='=' read -r name value; do
  [[ "$name" =~ ^EOLENT_TOKEN_[A-Z_]+$ ]] && export "$name=$value"
done <<<"$OUT"
[[ -n "${EOLENT_TOKEN_TENANT_A:-}" && -n "${EOLENT_TOKEN_TENANT_B:-}" ]] || { echo "The development helper printed no tokens" >&2; exit 1; }

export EOLENT_BASE_URL="http://localhost:$PORT" EOLENT_FIXTURES="$FIXTURES"
# The tenant directory of the running host caches a tenant for up to 10 s (Tenants:DirectoryCacheDuration); tenant B may be new.
sleep "${REALWORLD_CONFORMANCE_WAIT:-0}"
exec node --test "$@" "$EOLENT_CONFORMANCE"/tests/*.test.mjs
