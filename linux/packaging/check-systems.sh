#!/usr/bin/env bash
# Starts the packaged app on the oldest systems it supports, without a screen, and expects its core to read the machine.
# Needs Docker and the network; run it after package.sh.
set -euo pipefail
cd "$(dirname "$0")/../.."
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props | head -1)
image=TrayControlForServers-$version-linux-x64.AppImage

check() {
    docker run --rm --memory 1g --memory-swap 1g -v "$PWD/.artifacts/packages/$version:/app:ro" "$1" sh -ec '
        # A desktop always has the graphics libraries; these images do not.
        { apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends libegl1 libgl1 libopengl0; } >/dev/null 2>&1
        export QT_QPA_PLATFORM=offscreen HOME=/tmp XDG_RUNTIME_DIR=/tmp
        cd /tmp
        "/app/$0" --appimage-extract >/dev/null
        for library in $(find squashfs-root -name "*.so*" -type f); do
            if ldd "$library" 2>/dev/null | grep "not found"; then echo "needed by $library"; exit 1; fi
        done
        timeout 8 squashfs-root/AppRun >/dev/null 2>&1 || [ $? = 124 ]
        grep "this pc: connected" .config/*/host.log
    ' "$image" | sed "s/^/$1: /"
}

check debian:12-slim &
debian=$!
check ubuntu:24.04 &
ubuntu=$!
wait "$debian"
wait "$ubuntu"
