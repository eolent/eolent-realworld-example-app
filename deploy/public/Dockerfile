# The public image of the Compose stack (deploy/compose.yaml, service `caddy`): the Conduit site (site/) and the admin (web/), each built to static files, served by Caddy, which also proxies /api
# (both surfaces) and /openapi to the host. Build it from the folder of the solution: docker build -f deploy/public/Dockerfile -t realworld-public .
# The site calls the API on its own origin (/api), so the host needs no CORS setting in Production.

# The public site. What decides the install (package.json, the lock file, the vendored kit tarballs) is copied first, so that an edit of code does not install the packages again.
FROM node:24-alpine AS site
WORKDIR /site
COPY site/package.json site/package-lock.json ./
COPY site/kit ./kit
RUN npm ci --no-audit --no-fund
COPY site/ ./
# The API address the site is built for: a path on its own origin.
ARG SITE_API_URL=/api
RUN VITE_API_URL="$SITE_API_URL" npm run build

# The admin web project (web/): it signs in with RealWorld's own login on its origin, so it has no build settings.
FROM node:24-alpine AS admin
WORKDIR /web
COPY web/package.json web/package-lock.json ./
COPY web/kit ./kit
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN npm run build

FROM caddy:2-alpine
COPY deploy/public/Caddyfile /etc/caddy/Caddyfile
COPY --from=site /site/dist /srv/site
COPY --from=admin /web/dist /srv/admin
