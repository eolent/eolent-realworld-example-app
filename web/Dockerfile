# The public image of the application (docs/plans/deployment-kit.md of eolent-dotnet, K3): the web project built to static files, served by Caddy, which also gets the TLS certificate and sends /api and /openapi to the host
# (the service `host`). Build it from this folder: docker build -t realworld-admin .  The admin signs in through POST /api/users/login of the host, so it needs no build settings.
# The Compose stack of this application builds the admin and the public site together instead (deploy/front/Dockerfile).

# What decides the install (package.json, the lock file, and a folder kit/ of tarballs while the Eolent packages are not on npm) is picked out first, so that an edit of code does not install the packages again.
FROM node:24-alpine AS inputs
WORKDIR /ctx
COPY . .
RUN mkdir /inputs && cp package.json /inputs/ && { [ ! -f package-lock.json ] || cp package-lock.json /inputs/; } && { [ ! -d kit ] || cp -r kit /inputs/; }

FROM node:24-alpine AS build
WORKDIR /web
COPY --from=inputs /inputs ./
RUN npm ci --no-audit --no-fund
COPY . .
RUN npm run build

FROM caddy:2-alpine
COPY Caddyfile /etc/caddy/Caddyfile
COPY --from=build /web/dist /srv
