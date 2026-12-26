#!/usr/bin/env bash
# Starts a Kapwa image with compose.yaml, the way the README's "Self-hosting with Docker Compose" section
# says to, and checks that it answers and that it is the version expected, such as 0.1.0 or 0.1.0-dev.
# Usage: smoke-test.sh <image> <version>
set -euo pipefail

if [ "$#" -ne 2 ]; then
  echo "Usage: $0 <image> <version>" >&2
  exit 2
fi

image="$1"
version="$2"
repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
project="kapwa-smoke"
url="http://127.0.0.1:8080"

work_dir="$(mktemp -d)"

cleanup() {
  status=$?
  cd "$work_dir"
  if [ "$status" -ne 0 ]; then
    docker compose -p "$project" logs || true
  fi
  docker compose -p "$project" down -v || true
  cd /
  rm -rf "$work_dir"
  exit "$status"
}
trap cleanup EXIT

cp "$repo_root/compose.yaml" "$work_dir/"
cd "$work_dir"
printf 'POSTGRES_PASSWORD=smoketestpassword\nKAPWA_IMAGE=%s\n' "$image" > .env

# Compose pulls only what Docker does not hold: Postgres on a fresh machine, and never the image under test,
# which was just built here.
docker compose -p "$project" up -d --pull missing --wait --wait-timeout 120

healthy=false
for _ in $(seq 1 30); do
  if [ "$(curl -fsS "$url/health" 2> /dev/null)" = "Healthy" ]; then
    healthy=true
    break
  fi
  sleep 2
done
if [ "$healthy" != true ]; then
  echo "$url/health did not answer Healthy within 60 seconds." >&2
  exit 1
fi

index="$(curl -fsS "$url/")"
if [[ "$index" != *"<app-root>"* ]]; then
  echo "$url/ did not return the web app's index page." >&2
  exit 1
fi

script="$(grep -oE 'main-[A-Za-z0-9_-]+\.js' <<< "$index" | head -n 1 || true)"
script_headers="$(curl -fsS -o /dev/null -D - -H 'Accept-Encoding: br, gzip' "$url/$script")"
if [ -z "$script" ] || ! grep -qi '^content-encoding: br' <<< "$script_headers"; then
  echo "$url/$script, the web app's main script, did not arrive compressed." >&2
  exit 1
fi

# Kapwa logs its version when it starts: the version, then the first 7 characters of the commit it was built from.
logs="$(docker compose -p "$project" logs app)"
if ! [[ "$logs" =~ "Kapwa $version+"[0-9a-f]{7}" is starting." ]]; then
  echo "The log of $image does not say that Kapwa $version is starting." >&2
  exit 1
fi

# The media folder is a named volume that starts as a copy of the image's folder, and Kapwa refuses to start
# unless it can write there, so a healthy start already shows the volume belongs to Kapwa's user.
echo "Smoke test passed for $image, version $version."
