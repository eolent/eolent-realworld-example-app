#!/usr/bin/env bash
# Starts RealWorld for development: PostgreSQL in Docker, the migrations, the host on http://localhost:8000 (Development settings).
# Idempotent: what already runs is left running. It writes only inside the application folder (.dev/: the pid and the log of the host).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
STATE="$ROOT/.dev"
CONTAINER="${REALWORLD_PG_CONTAINER:-realworld-postgres}"
PG_PORT="${REALWORLD_PG_PORT:-54329}"
PORT="${REALWORLD_PORT:-8000}"
# A local development database: the password is the development value of the container, not a secret.
export APP_CONNECTION="${APP_CONNECTION:-Host=localhost;Port=$PG_PORT;Username=postgres;Password=postgres;Database=realworld}"
export ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Development}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
mkdir -p "$STATE"

ready() { curl -fsS "http://localhost:$PORT/health/ready" >/dev/null 2>&1; }

if [[ -f "$STATE/host.pid" ]] && kill -0 "$(cat "$STATE/host.pid")" 2>/dev/null && ready; then
  echo "RealWorld is already up on http://localhost:$PORT"
  exit 0
fi

# PostgreSQL
if [[ "$(docker inspect -f '{{.State.Running}}' "$CONTAINER" 2>/dev/null || true)" == "true" ]]; then
  :
elif docker inspect "$CONTAINER" >/dev/null 2>&1; then
  docker start "$CONTAINER" >/dev/null
else
  docker run -d --name "$CONTAINER" -e POSTGRES_PASSWORD=postgres -e POSTGRES_DB=realworld -p "127.0.0.1:$PG_PORT:5432" postgres:17-alpine >/dev/null
fi
for _ in $(seq 1 60); do
  docker exec "$CONTAINER" pg_isready -U postgres -d realworld >/dev/null 2>&1 && break
  sleep 1
done
docker exec "$CONTAINER" pg_isready -U postgres -d realworld >/dev/null || { echo "PostgreSQL did not start" >&2; exit 1; }

# Build, migrate, start
cd "$ROOT"
dotnet build src/RealWorld.Host -c Debug -v quiet -nologo >"$STATE/build.log" 2>&1 || { cat "$STATE/build.log" >&2; exit 1; }
cd "$ROOT/src/RealWorld.Host"
dotnet bin/Debug/net10.0/RealWorld.Host.dll --migrate

if [[ -f "$STATE/host.pid" ]] && kill -0 "$(cat "$STATE/host.pid")" 2>/dev/null; then
  kill "$(cat "$STATE/host.pid")" 2>/dev/null || true
  sleep 1
fi
ASPNETCORE_URLS="http://localhost:$PORT" nohup dotnet bin/Debug/net10.0/RealWorld.Host.dll >"$STATE/host.log" 2>&1 &
echo $! >"$STATE/host.pid"

for _ in $(seq 1 120); do
  if ready; then
    echo "RealWorld is up on http://localhost:$PORT"
    exit 0
  fi
  if ! kill -0 "$(cat "$STATE/host.pid")" 2>/dev/null; then
    echo "The host stopped; its log:" >&2
    tail -50 "$STATE/host.log" >&2
    exit 1
  fi
  sleep 0.5
done
echo "The host did not answer on http://localhost:$PORT; its log is $STATE/host.log" >&2
exit 1
