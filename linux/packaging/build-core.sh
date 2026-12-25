#!/usr/bin/env bash
# Builds the core: into .artifacts/linux/core, or with "demo" one with pretend servers into .artifacts/linux/core-demo.
set -euo pipefail
cd "$(dirname "$0")/../.."
out=.artifacts/linux/core
options=()
if [ "${1:-}" = demo ]; then
    out=.artifacts/linux/core-demo
    options=(-p:Demo=true)
fi
KIT_DOTNET_MEMORY=${KIT_DOTNET_MEMORY:-4g} external/winui-app-kit/scripts/dotnet publish linux/core/TrayControlForServers.Core.csproj \
    --configuration Release "${options[@]}" --output "$out" --verbosity quiet
