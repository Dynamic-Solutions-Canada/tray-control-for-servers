#!/bin/sh
# Pictures of every window without a desktop, into .artifacts/evidence/linux-preview. Arguments: theme and language.
set -eu
cd "$(dirname "$0")/../../.."
[ -x .artifacts/linux/core-demo/tray-control-core ] || { echo "Build the core with pretend servers first: npm run preview:linux" >&2; exit 1; }
out=.artifacts/evidence/linux-preview
mkdir -p "$out"
docker run --rm --network none --memory 2g --memory-swap 2g --user "$(id -u):$(id -g)" -e HOME=/tmp -e TZ=America/Toronto \
    -e PYTHONPATH=/opt/site:/src/linux:/src/linux/kit -v "$PWD:/src" -w /src tray-control-linux:local \
    python3 linux/tests/preview/preview.py .artifacts/linux/core-demo/tray-control-core linux/tests/preview/servers.json \
    linux/tests/preview/ssh-config "$out/${1:-dark}-${2:-en-US}" "${1:-dark}" "${2:-en-US}"
