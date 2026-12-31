FROM node:26-alpine AS build
WORKDIR /app

COPY Musically.Web/package*.json ./
RUN npm ci

COPY Musically.Web/. ./

RUN npm run build

FROM caddy:2-alpine AS final
ARG RAILWAY_GIT_COMMIT_SHA=dev
COPY infra/docker/Dockerfiles/Caddyfile /etc/caddy/Caddyfile
COPY --from=build /app/dist /srv
RUN printf '{"commitSha":"%s"}\n' "$RAILWAY_GIT_COMMIT_SHA" > /srv/version.json
EXPOSE 8080
