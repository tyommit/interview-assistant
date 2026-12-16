#!/bin/bash
set -euo pipefail

if [[ $# != 3 || -z "${1:-}" || -z "${2:-}" || "$3" != *.app ]]; then
    echo "Usage: bash bundle.sh PUBLISH_DIRECTORY IA_AUDIO NEW_OUTPUT.app" >&2
    exit 64
fi

src="$(cd "$(dirname "$0")" && pwd -P)"
publish="$(cd "$1" && pwd -P)"
helper="$2"
host=InterviewAssistant
if [[ ! -f "$publish/$host" || ! -f "$publish/$host.dll" ||
      ! -f "$publish/libcoreclr.dylib" || ! -f "$helper" ]]; then
    echo "A self-contained macOS publish directory and the compiled helper are required." >&2
    exit 1
fi
arch="$(lipo -archs "$publish/$host")"
if [[ "$arch" != arm64 && "$arch" != x86_64 ]]; then
    echo "Expected an osx-arm64 or osx-x64 app host." >&2
    exit 1
fi
lipo "$helper" -verify_arch "$arch"
plutil -lint "$src/Info.plist"

mkdir -p "$(dirname "$3")"
app="$(cd "$(dirname "$3")" && pwd -P)/$(basename "$3")"
if [[ "$app" == "$publish/"* ]]; then
    echo "The output must be outside the publish directory." >&2
    exit 1
fi
# A pre-existing bundle may contain stale libraries. Never merge or overwrite it.
mkdir "$app"
bin="$app/Contents/MacOS"
mkdir -p "$bin" "$app/Contents/Resources"
cp "$src/Info.plist" "$app/Contents/Info.plist"
ditto "$publish" "$bin"
install -m 755 "$helper" "$bin/ia-audio"
chmod 755 "$bin/$host"

# macOS treats Contents/MacOS as nested code, including the .NET assemblies
# and JSON files. Non-Mach-O signatures use extended attributes, so archive
# this bundle with ditto -c -k --sequesterRsrc --keepParent.
find "$bin" -type f -print0 | while IFS= read -r -d '' item; do
    if [[ "$item" == "$bin/$host" ]]; then continue; fi
    codesign --force --sign - --timestamp=none "$item"
done
# Signing the outer bundle also signs the main executable.
codesign --force --sign - --timestamp=none "$app"
codesign --verify --strict --verbose=2 "$bin/ia-audio"
codesign --verify --deep --strict --verbose=2 "$app"
