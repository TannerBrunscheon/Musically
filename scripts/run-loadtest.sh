#!/usr/bin/env bash
set -euo pipefail

# Musically Load & Stress Harness runner (uses native .NET 11 if installed, or mcr.microsoft.com/dotnet/sdk:11.0 via Docker).
#
# Examples:
#   # 1. Boot local Docker Compose stack, run 20x50 (1,000 WS) + API crash recovery, tear down:
#   ./scripts/run-loadtest.sh compose standard
#
#   # 2. Boot local Docker Compose stack & run max scale (20x100 = 2,000 WS):
#   ./scripts/run-loadtest.sh compose max-scale
#
#   # 3. Boot local Docker Compose stack & sweep 5x20 -> 10x50 -> 20x50 -> 20x100:
#   ./scripts/run-loadtest.sh compose ramp-sweep
#
#   # 4. Hit remote develop endpoint (zero-auth WebSocket + HTTP + Media burst):
#   ./scripts/run-loadtest.sh remote https://musically-test.northforty.dev --ws-connections 400
#
#   # 5. Hit remote develop endpoint with full Host + Player rooms (pass your musically.auth cookie):
#   MUSICALLY_AUTH_COOKIE="<cookie>" ./scripts/run-loadtest.sh remote https://musically-test.northforty.dev --mode full-game --rooms 10 --players-per-room 50

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
REPORT_DIR="artifacts/loadtest"
mkdir -p "$REPO_ROOT/$REPORT_DIR"

run_dotnet_loadtest() {
  if command -v dotnet >/dev/null 2>&1 && dotnet --list-sdks 2>/dev/null | grep -qE '^11\.'; then
    (
      cd "$REPO_ROOT"
      dotnet build --disable-build-servers Musically.LoadTest/Musically.LoadTest.csproj -c Release --verbosity minimal
      dotnet Musically.LoadTest/bin/Release/net11.0/Musically.LoadTest.dll "$@"
    )
  else
    local docker_gid=""
    if [ -S /var/run/docker.sock ]; then
      docker_gid="$(stat -c '%g' /var/run/docker.sock 2>/dev/null || true)"
    fi
    local group_args=()
    if [ -n "$docker_gid" ]; then
      group_args=(--group-add "$docker_gid")
    fi
    docker run --rm --network host \
      -u "$(id -u):$(id -g)" \
      "${group_args[@]}" \
      -e HOME=/tmp \
      -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
      -e MUSICALLY_AUTH_COOKIE="${MUSICALLY_AUTH_COOKIE:-}" \
      -e LOADTEST_HOST_COOKIE="${LOADTEST_HOST_COOKIE:-}" \
      -v "$REPO_ROOT:/src" \
      -v /var/run/docker.sock:/var/run/docker.sock \
      -w /src \
      mcr.microsoft.com/dotnet/sdk:11.0 \
      dotnet build --disable-build-servers Musically.LoadTest/Musically.LoadTest.csproj -c Release --verbosity minimal
    docker run --rm --network host \
      -u "$(id -u):$(id -g)" \
      "${group_args[@]}" \
      -e HOME=/tmp \
      -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
      -e MUSICALLY_AUTH_COOKIE="${MUSICALLY_AUTH_COOKIE:-}" \
      -e LOADTEST_HOST_COOKIE="${LOADTEST_HOST_COOKIE:-}" \
      -v "$REPO_ROOT:/src" \
      -v /var/run/docker.sock:/var/run/docker.sock \
      -w /src \
      mcr.microsoft.com/dotnet/sdk:11.0 \
      dotnet Musically.LoadTest/bin/Release/net11.0/Musically.LoadTest.dll "$@"
  fi
}

SUBCMD="${1:-help}"
shift || true

case "$SUBCMD" in
  compose)
    PROFILE="${1:-standard}"
    shift || true
    cd "$REPO_ROOT"
    cleanup() {
      docker compose -f infra/docker/docker-compose.yaml down -v >/dev/null 2>&1 || true
    }
    trap cleanup EXIT

    docker compose -f infra/docker/docker-compose.yaml up --build -d
    for _ in $(seq 1 40); do
      if curl -fsS http://127.0.0.1:8080/api/health 2>/dev/null | grep -q '"database":"connected"'; then
        break
      fi
      sleep 3
    done

    STAMP="$(date -u +%Y%m%d-%H%M%S)"
    ARGS=(
      --target-url http://127.0.0.1:8080
      --db-connection "Host=127.0.0.1;Port=5432;Database=musicallydb;Username=musicallyuser;Password=localdevpassword"
      --json-out "$REPORT_DIR/compose-$PROFILE-$STAMP.json"
      --md-out "$REPORT_DIR/compose-$PROFILE-$STAMP.md"
    )

    case "$PROFILE" in
      standard)
        ARGS+=(--mode full-game --rooms 20 --players-per-room 50 --rounds 2 --crash-container musically_api_local)
        ;;
      max-scale)
        ARGS+=(--mode full-game --rooms 20 --players-per-room 100 --rounds 2)
        ;;
      ramp-sweep)
        ARGS+=(--mode ramp-sweep --ramp-steps "5x20,10x50,20x50,20x100")
        ;;
      *)
        echo "Unknown compose profile '$PROFILE'. Use: standard | max-scale | ramp-sweep" >&2
        exit 2
        ;;
    esac

    ARGS+=("$@")
    run_dotnet_loadtest "${ARGS[@]}"
    ;;

  remote)
    TARGET="${1:-https://musically-test.northforty.dev}"
    if [ $# -gt 0 ]; then
      shift
    fi
    STAMP="$(date -u +%Y%m%d-%H%M%S)"
    run_dotnet_loadtest \
      --target-url "$TARGET" \
      --enable-sla-gate false \
      --json-out "$REPORT_DIR/remote-$STAMP.json" \
      --md-out "$REPORT_DIR/remote-$STAMP.md" \
      "$@"
    ;;

  *)
    sed -n '3,20p' "$0"
    exit 0
    ;;
esac
