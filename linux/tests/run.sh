#!/usr/bin/env bash
# Checks the interface and its kit: style, format, then the unit tests. Needs Docker, and nothing else installed.
#   linux/tests/run.sh             check (npm run test:linux)
#   linux/tests/run.sh --format    rewrite to the style (npm run format:linux)
set -euo pipefail
cd "$(dirname "$0")/../.."

image=tray-control-linux:local
docker build --quiet --tag "$image" linux/packaging >/dev/null

if [ "${1:-}" = --format ]; then
    steps='ruff check --fix . && ruff format .'
else
    steps='ruff check . && ruff format --check . && python3 -m unittest discover -t tests -s tests/unit'
fi
docker run --rm --network none --memory 1g --memory-swap 1g --user "$(id -u):$(id -g)" -v "$PWD:/src" -w /src/linux \
    -e HOME=/tmp -e RUFF_NO_CACHE=true -e PYTHONDONTWRITEBYTECODE=1 -e PYTHONPATH=/opt/site:/src/linux:/src/linux/kit -e QT_QPA_PLATFORM=offscreen \
    "$image" sh -ec "$steps"
