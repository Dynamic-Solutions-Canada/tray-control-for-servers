#!/usr/bin/env bash
# Builds the AppImage into .artifacts/packages/<version>/ (LAYOUT-10): npm run package:linux.
# Needs Docker. The parts that need the network come first; the package itself is made in a container without one.
set -euo pipefail
cd "$(dirname "$0")/../.."

image=tray-control-linux:local
runtime=.artifacts/linux/runtime/runtime-x86_64
runtime_url=https://github.com/AppImage/type2-runtime/releases/download/continuous/runtime-x86_64
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props | head -1)
sdk=$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' global.json | head -1)

docker build --quiet --tag "$image" linux/packaging >/dev/null
linux/packaging/build-core.sh

# The small program every AppImage starts with. Only the reviewed file is ever used: when upstream replaces it, this
# stops, and runtime-lock.txt is updated on purpose.
if [ ! -f "$runtime" ]; then
    mkdir -p "$(dirname "$runtime")"
    curl --fail --silent --show-error --location --max-time 120 --output "$runtime.new" "$runtime_url"
    mv "$runtime.new" "$runtime"
fi
(cd "$(dirname "$runtime")" && sha256sum --check --quiet "$OLDPWD/linux/packaging/runtime-lock.txt")

# .NET's own licence, as the core contains its runtime.
mkdir -p .artifacts/linux/licenses
docker run --rm "mcr.microsoft.com/dotnet/sdk:$sdk" sh -c 'cat /usr/share/dotnet/LICENSE.txt; echo; cat /usr/share/dotnet/ThirdPartyNotices.txt' \
    >.artifacts/linux/licenses/dotnet.txt

mkdir -p ".artifacts/packages/$version"
docker run --rm --network none --memory 3g --memory-swap 3g --cpus 4 --user "$(id -u):$(id -g)" -e HOME=/tmp -e PYTHONPATH= \
    -v "$PWD:/src" -w /src "$image" python3 linux/packaging/stage.py "$version"
