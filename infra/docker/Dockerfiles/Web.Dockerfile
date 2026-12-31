FROM node:26-alpine AS build
WORKDIR /app

COPY Musically.Web/package*.json ./
RUN npm ci

COPY Musically.Web/. ./

RUN npm run build

FROM caddy:2-alpine AS final
COPY infra/docker/Dockerfiles/Caddyfile /etc/caddy/Caddyfile
COPY --from=build /app/dist /srv
EXPOSE 8080
