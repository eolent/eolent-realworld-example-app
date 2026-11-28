#!/usr/bin/env bash
# Starts the application for development: PostgreSQL in Docker (port 54329), the migrations, and the host on http://localhost:8000 (Development environment), in the background.
# Idempotent: what already runs is left running. The pid and the log of the host are in .dev/. Writes nothing outside the application folder (the database lives in its Docker container).
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
mkdir -p .dev
pg=realworld-dev-postgres
pg_port=54329
host_port=8000
connection="Host=localhost;Port=${pg_port};Username=postgres;Password=postgres;Database=realworld_dev"

if [[ -z "$(docker ps -q -f "name=^${pg}$")" ]]; then
  if [[ -n "$(docker ps -aq -f "name=^${pg}$")" ]]; then
    docker start "$pg" >/dev/null
  else
    # A development database: its password is a development value and it listens on the loopback interface only.
    docker run -d --name "$pg" -e POSTGRES_PASSWORD=postgres -e POSTGRES_DB=realworld_dev -p "127.0.0.1:${pg_port}:5432" postgres:17-alpine >/dev/null
  fi
fi
for _ in $(seq 1 60); do
  docker exec "$pg" pg_isready -U postgres -d realworld_dev >/dev/null 2>&1 && break
  sleep 1
done
docker exec "$pg" pg_isready -U postgres -d realworld_dev >/dev/null

if curl -fsS "http://localhost:${host_port}/health/ready" >/dev/null 2>&1; then
  echo "The host already answers on http://localhost:${host_port}."
  exit 0
fi

dotnet build src/RealWorld.Host/RealWorld.Host.csproj -nologo -v quiet -clp:ErrorsOnly >.dev/build.log 2>&1 || { cat .dev/build.log; exit 1; }
# --migrate applies the migrations and exits (the Development host would apply them too; doing it first gives a clear failure).
ASPNETCORE_ENVIRONMENT=Development APP_CONNECTION="$connection" dotnet src/RealWorld.Host/bin/Debug/net10.0/RealWorld.Host.dll --contentRoot "$root/src/RealWorld.Host" --migrate >.dev/migrate.log 2>&1 || { cat .dev/migrate.log; exit 1; }

ASPNETCORE_ENVIRONMENT=Development APP_CONNECTION="$connection" ASPNETCORE_URLS="http://localhost:${host_port}" \
  nohup dotnet src/RealWorld.Host/bin/Debug/net10.0/RealWorld.Host.dll --contentRoot "$root/src/RealWorld.Host" >.dev/host.log 2>&1 &
echo $! >.dev/host.pid

for _ in $(seq 1 120); do
  if curl -fsS "http://localhost:${host_port}/health/ready" >/dev/null 2>&1; then
    echo "The host answers on http://localhost:${host_port}."
    exit 0
  fi
  if ! kill -0 "$(cat .dev/host.pid)" 2>/dev/null; then
    echo "The host stopped; its log:"; tail -n 60 .dev/host.log; exit 1
  fi
  sleep 1
done
echo "The host did not answer in time; its log:"; tail -n 60 .dev/host.log
exit 1
