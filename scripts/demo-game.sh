#!/usr/bin/env bash
set -euo pipefail

# Musically Automated Demo Game & Realistic Leaderboard Runner
#
# Examples:
#   # 1. Local Docker Compose: automated Host + 15 bots (no external auth needed):
#   ./scripts/demo-game.sh local
#   ./scripts/demo-game.sh local --bots 20 --rounds 5
#
#   # 2. Remote Develop Crowd Bots (NO cookies needed):
#   #    Host a room in your browser at https://musically-test.northforty.dev/host (for speaker audio),
#   #    then pass the Room Code to fill your lobby with 15 realistic bots:
#   ./scripts/demo-game.sh remote ABCD
#   ./scripts/demo-game.sh remote ABCD https://musically-test.northforty.dev --bots 20
#
#   # 3. Remote Develop Automated Host + Bots (pass your musically.auth cookie):
#   MUSICALLY_AUTH_COOKIE="<cookie>" ./scripts/demo-game.sh host https://musically-test.northforty.dev

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"

run_dotnet_demo() {
  if command -v dotnet >/dev/null 2>&1 && dotnet --list-sdks 2>/dev/null | grep -qE '^11\.'; then
    (
      cd "$REPO_ROOT"
      dotnet restore Musically.LoadTest/Musically.LoadTest.csproj --verbosity quiet
      dotnet build --no-restore --disable-build-servers Musically.LoadTest/Musically.LoadTest.csproj -c Release --verbosity minimal >/dev/null
      exec dotnet Musically.LoadTest/bin/Release/net11.0/Musically.LoadTest.dll "$@"
    )
  else
    local tty_args=()
    if [ -t 0 ] && [ -t 1 ]; then
      tty_args=(-it)
    fi

    mkdir -p "${HOME}/.nuget/packages"

    docker run --rm --init "${tty_args[@]}" --network host \
      -u "$(id -u):$(id -g)" \
      -e HOME=/tmp \
      -e NUGET_PACKAGES=/nuget \
      -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
      -e MUSICALLY_AUTH_COOKIE="${MUSICALLY_AUTH_COOKIE:-}" \
      -e LOADTEST_HOST_COOKIE="${LOADTEST_HOST_COOKIE:-}" \
      -v "${HOME}/.nuget/packages:/nuget" \
      -v "$REPO_ROOT:/src" \
      -w /src \
      mcr.microsoft.com/dotnet/sdk:11.0 \
      bash -lc '
        set -euo pipefail
        dotnet restore Musically.LoadTest/Musically.LoadTest.csproj --verbosity quiet
        dotnet build --no-restore --disable-build-servers Musically.LoadTest/Musically.LoadTest.csproj -c Release --verbosity minimal >/dev/null
        exec dotnet Musically.LoadTest/bin/Release/net11.0/Musically.LoadTest.dll "$@"
      ' _ "$@"
  fi
}

SUBCMD="${1:-help}"
shift || true

case "$SUBCMD" in
  local)
    cd "$REPO_ROOT"
    cleanup() {
      docker compose -f infra/docker/docker-compose.yaml down -v >/dev/null 2>&1 || true
    }
    trap cleanup EXIT

    echo "Starting local Musically stack via Docker Compose..."
    docker compose -f infra/docker/docker-compose.yaml up --build -d
    for _ in $(seq 1 40); do
      if curl -fsS http://127.0.0.1:8080/api/health 2>/dev/null | grep -q '"database":"connected"'; then
        break
      fi
      sleep 3
    done

    run_dotnet_demo \
      --mode demo-game \
      --target-url http://127.0.0.1:8080 \
      --db-connection "Host=127.0.0.1;Port=5432;Database=musicallydb;Username=musicallyuser;Password=localdevpassword" \
      "$@"
    ;;

  remote)
    if [ $# -lt 1 ] || [[ "$1" == --* ]]; then
      echo "Usage: $0 remote <ROOM_CODE> [baseUrl] [extra flags...]" >&2
      exit 2
    fi

    ROOM_CODE="$1"
    shift

    TARGET="https://musically-test.northforty.dev"
    if [ $# -gt 0 ] && [[ "$1" != --* ]]; then
      TARGET="$1"
      shift
    fi

    run_dotnet_demo \
      --mode demo-game \
      --target-url "$TARGET" \
      --room-code "$ROOM_CODE" \
      "$@"
    ;;

  host)
    TARGET="https://musically-test.northforty.dev"
    if [ $# -gt 0 ] && [[ "$1" != --* ]]; then
      TARGET="$1"
      shift
    fi

    run_dotnet_demo \
      --mode demo-game \
      --target-url "$TARGET" \
      "$@"
    ;;

  *)
    sed -n '3,20p' "$0"
    exit 0
    ;;
esac
