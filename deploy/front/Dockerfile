# The public image of the stack: the RealWorld site (site/) and the admin web project (web/) as static files, served by Caddy, which also sends /api and /openapi to the host.
# Build it from the folder of the solution (the compose file does): docker build -f deploy/front/Dockerfile -t realworld-front .
# The kit packages (@eolent/*) are tarballs in site/kit and web/kit while they are not on npm.
FROM node:24-alpine AS site
WORKDIR /site
COPY site/package.json site/package-lock.json ./
COPY site/kit ./kit
RUN npm ci --no-audit --no-fund
COPY site/ ./
# The site calls the API on its own origin: Caddy proxies /api to the host.
ENV VITE_API_URL=/api
RUN npm run build

FROM node:24-alpine AS admin
WORKDIR /web
COPY web/package.json web/package-lock.json ./
COPY web/kit ./kit
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN npm run build

FROM caddy:2-alpine
COPY deploy/front/Caddyfile /etc/caddy/Caddyfile
COPY --from=site /site/dist /srv/site
COPY --from=admin /web/dist /srv/admin
