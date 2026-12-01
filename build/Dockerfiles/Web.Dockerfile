FROM node:26-alpine AS build
WORKDIR /app

COPY Musically.Web/package*.json ./
RUN npm ci

COPY Musically.Web/. ./

# Build-time Vite configuration (passed automatically by Railway or docker-compose)
ARG VITE_API_URL
ARG VITE_SIGNALR_URL
ENV VITE_API_URL=$VITE_API_URL \
    VITE_SIGNALR_URL=$VITE_SIGNALR_URL

RUN npm run build

FROM caddy:2-alpine AS final
COPY build/Dockerfiles/Caddyfile /etc/caddy/Caddyfile
COPY --from=build /app/dist /srv
EXPOSE 8080
