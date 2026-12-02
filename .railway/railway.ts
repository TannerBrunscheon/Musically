import { defineRailway, github, group, postgres, project, service } from "railway/iac";

/**
 * Musically Railway Infrastructure as Code (.railway/railway.ts).
 *
 * Manages both Railway `test` (tracking `develop`, app sleeping enabled)
 * and `production` (tracking `main`, always awake for active SignalR WebSockets).
 *
 * Non-secret env wiring (Postgres references, private API URL, CORS) is declared
 * here so initial deployment works out of the box. Once you add secret env vars
 * (`Logto__ClientId`, `Logto__ClientSecret`, `Spotify__ClientSecret`, etc.) starting
 * in Card 002/005, list them here with `preserve()` so IaC retains them safely.
 */
export default defineRailway((ctx) => {
  const isProd = ctx.environment === "production";
  const branch = isProd ? "main" : "develop";
  const repoSource = github("TannerBrunscheon/Musically", {
    branch,
    checkSuites: false,
  });

  // Managed PostgreSQL (primary persistence + PostgreSignalR LISTEN/NOTIFY backplane).
  const db = postgres("Postgres", {
    region: "us-east4-eqdc4a",
  });

  // One-shot Flyway schema migration service (migrations/ only — never mounts seeds/).
  const flyway = service("Flyway", {
    source: repoSource,
    build: {
      builder: "DOCKERFILE",
      dockerfilePath: "/build/Dockerfiles/Flyway.Dockerfile",
      watchPatterns: [
        "/Musically.Database/migrations/**",
        "/build/Dockerfiles/Flyway.Dockerfile",
      ],
    },
    start: "flyway migrate",
    replicas: { "us-east4-eqdc4a": 1 },
    deploy: {
      runtime: "V2",
      restartPolicyType: "NEVER",
      sleepApplication: true,
    },
    env: {
      FLYWAY_URL:
        "jdbc:postgresql://${{Postgres.PGHOST}}:${{Postgres.PGPORT}}/${{Postgres.PGDATABASE}}",
      FLYWAY_USER: db.env.PGUSER,
      FLYWAY_PASSWORD: db.env.PGPASSWORD,
      // Wait for Postgres to accept TCP connections during initial project provisioning.
      FLYWAY_CONNECT_RETRIES: "10",
    },
  });

  // Private .NET 10 LTS API + SignalR Hub (proxied internally via Caddy).
  // v1 invariant: strictly 1 replica because PostgreSignalR only broadcasts server->client.
  const api = service("API", {
    source: repoSource,
    build: {
      builder: "DOCKERFILE",
      dockerfilePath: "/build/Dockerfiles/API.Dockerfile",
      watchPatterns: [
        "/Musically.API/**",
        "/Directory.Packages.props",
        "/build/Dockerfiles/API.Dockerfile",
      ],
    },
    healthcheck: "/health",
    replicas: { "us-east4-eqdc4a": 1 },
    deploy: {
      runtime: "V2",
      sleepApplication: !isProd,
      restartPolicyType: "ON_FAILURE",
      restartPolicyMaxRetries: 10,
    },
    env: {
      ASPNETCORE_ENVIRONMENT: isProd ? "Production" : "Staging",
      ASPNETCORE_URLS: "http://+:8080",
      DBConnectionString:
        "Host=${{Postgres.PGHOST}};Port=${{Postgres.PGPORT}};Database=${{Postgres.PGDATABASE}};Username=${{Postgres.PGUSER}};Password=${{Postgres.PGPASSWORD}}",
      Cors__AllowedOrigins__0: "https://${{Web.RAILWAY_PUBLIC_DOMAIN}}",
      // Starting in Card 002 / 005, add shared Logto / Spotify keys with `preserve()`:
      // Logto__Authority: preserve(),
      // Logto__ClientId: preserve(),
      // Logto__ClientSecret: preserve(),
      // Auth__BootstrapAdminEmail: preserve(),
      // Spotify__ClientId: preserve(),
      // Spotify__ClientSecret: preserve(),
    },
  });

  // Public Vue 3 SPA served via Caddy 2 (proxies /api/*, /hubs/*, /media/* -> API).
  const web = service("Web", {
    source: repoSource,
    build: {
      builder: "DOCKERFILE",
      dockerfilePath: "/build/Dockerfiles/Web.Dockerfile",
      watchPatterns: [
        "/Musically.Web/**",
        "/build/Dockerfiles/Web.Dockerfile",
        "/build/Dockerfiles/Caddyfile",
      ],
    },
    healthcheck: "/caddy-health",
    replicas: { "us-east4-eqdc4a": 1 },
    deploy: {
      runtime: "V2",
      sleepApplication: !isProd,
      restartPolicyType: "ON_FAILURE",
      restartPolicyMaxRetries: 10,
    },
    env: {
      API_INTERNAL_URL: "http://${{API.RAILWAY_PRIVATE_DOMAIN}}:8080",
    },
    // Optional custom domain for production (uncomment once DNS is ready):
    // ...(isProd ? { domains: [{ domain: "musically.yourdomain.com", port: 8080 }] } : {}),
  });

  const frontendGroup = group("Frontend", [web]);
  const apiGroup = group("API", [api]);
  const databaseGroup = group("Database", [db, flyway]);

  return project("Musically", {
    resources: [frontendGroup, apiGroup, databaseGroup],
  });
});
