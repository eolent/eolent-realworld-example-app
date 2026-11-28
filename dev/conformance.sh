#!/usr/bin/env bash
# Runs the Eolent conformance suite (the folder $EOLENT_CONFORMANCE) against /api/v1 of the application that dev/up.sh started. It starts nothing itself.
# The fixtures are dev/conformance-fixtures.json: tenant A is the application's one (fixed) tenant; tenant B and its reader exist only for this run, in the development database.
# Tokens: tenant A is the bootstrap moderator (it signs in through POST /api/users/login); the others are minted with the host's own signing key by `--mint-token`, which works in the
# Development environment only (the host refuses it elsewhere and has no endpoint for it).
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
base="${EOLENT_BASE_URL:-http://localhost:8000}"
suite="${EOLENT_CONFORMANCE:?set EOLENT_CONFORMANCE to the folder of the Eolent conformance suite}"
curl -fsS "$base/health/ready" >/dev/null || { echo "The application does not answer on $base: run dev/up.sh first."; exit 1; }

tenant_b=01937f6e-3c2a-7b40-9a65-6c0d1e2f3a4c
reader_b=01937f6e-3c2a-7b40-9a65-00000000b0b0
docker exec -i realworld-dev-postgres psql -q -U postgres -d realworld_dev -v ON_ERROR_STOP=1 >/dev/null <<SQL
insert into tenants_tenants ("Id", "Slug", "Name", "Status", "CreatedAt", "Version", "UpdatedAt")
  values ('$tenant_b', 'conformance-b', 'Conformance B', 'Active', now(), md5(random()::text), now()) on conflict do nothing;
insert into conduit_accounts ("Id", "TenantId", "Username", "Email", "Bio", "Image", "PasswordHash", "IsModerator", "CreatedAt", "Version", "UpdatedAt")
  values ('$reader_b', '$tenant_b', 'reader-b', 'reader-b@conformance.local', null, null, 'none', true, now(), md5(random()::text), now()) on conflict ("Id") do update set "IsModerator" = true;
SQL

dll="src/RealWorld.Host/bin/Debug/net10.0/RealWorld.Host.dll"
[[ -f "$dll" ]] || dotnet build src/RealWorld.Host/RealWorld.Host.csproj -nologo -v quiet >/dev/null
mint() { ASPNETCORE_ENVIRONMENT=Development dotnet "$dll" --contentRoot "$root/src/RealWorld.Host" --mint-token "$@"; }
login='{"user":{"email":"moderator@conduit.local","password":"moderator-password-dev"}}'
EOLENT_TOKEN_TENANT_A="$(curl -fsS "$base/api/users/login" -H 'content-type: application/json' -d "$login" | node -e 'let s="";process.stdin.on("data",d=>s+=d).on("end",()=>console.log(JSON.parse(s).user.token))')"
EOLENT_TOKEN_TENANT_B="$(mint "sub=$reader_b" "tenant=$tenant_b")"
EOLENT_TOKEN_TENANT_A_LIMITED="$(mint "sub=$(node -e 'console.log(crypto.randomUUID())')")"
EOLENT_TOKEN_HOST="$(mint "sub=$(node -e 'console.log(crypto.randomUUID())')" tenant=none)"
export EOLENT_TOKEN_TENANT_A EOLENT_TOKEN_TENANT_B EOLENT_TOKEN_TENANT_A_LIMITED EOLENT_TOKEN_HOST
export EOLENT_BASE_URL="$base" EOLENT_FIXTURES="$root/dev/conformance-fixtures.json" EOLENT_AUDIT_WAIT_MS="${EOLENT_AUDIT_WAIT_MS:-20000}"
node --test "$suite"/tests/*.test.mjs
