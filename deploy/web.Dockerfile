# Build the website, then serve it with Caddy (static files + HTTPS + reverse proxy to the API).
FROM node:22-alpine AS build
WORKDIR /web
COPY camcare-web/package.json camcare-web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY camcare-web/ ./
RUN npm run build

FROM caddy:2-alpine
COPY deploy/Caddyfile /etc/caddy/Caddyfile
COPY --from=build /web/dist /srv
