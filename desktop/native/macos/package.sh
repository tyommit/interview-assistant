#!/bin/bash
# Run from the repository root on a clean macOS runner. Keep the cross-built
# archive separate from a bundle that was actually launched on this CPU.
set -euo pipefail
case "${1:-}:${2:-}" in
  osx-arm64:native|osx-arm64:cross) cpu=arm64 ;;
  osx-x64:native) cpu=x86_64 ;;
  *) echo "Expected osx-arm64 or osx-x64 and native or cross" >&2; exit 64 ;;
esac
if [[ "$2" == native && "$(uname -m)" != "$cpu" ]]; then
  echo "Native startup requires a $cpu runner." >&2
  exit 1
fi

out="$(mktemp -d "${RUNNER_TEMP:?}/ia-$1.XXXXXX")"
dist="$PWD/desktop/dist/$1"
mkdir -p "$dist"
archive="InterviewAssistant-1.5.0-preview-$1.zip"
app="Interview Assistant.app"
bash desktop/native/macos/build.sh "$out/ia-audio" "$cpu"
dotnet publish desktop/App/InterviewAssistant.csproj -c Release -r "$1" \
  --self-contained true -p:DebugType=None -p:DebugSymbols=false -o "$out/publish"
bash desktop/native/macos/bundle.sh "$out/publish" "$out/ia-audio" "$out/$app"

cd "$dist"
ditto -c -k --sequesterRsrc --keepParent "$out/$app" "$archive"
ditto -x -k "$archive" "$out/check"
codesign --verify --deep --strict "$out/check/$app"
bin="$out/check/$app/Contents/MacOS"
for item in InterviewAssistant ia-audio libcoreclr.dylib; do
  lipo "$bin/$item" -verify_arch "$cpu"
done
if [[ "$2" == native ]]; then
  "$bin/ia-audio" self-test
  "$bin/InterviewAssistant" --en --smoke-test
  "$bin/InterviewAssistant" --ru --smoke-test
fi
shasum -a 256 "$archive" > "$archive.sha256"
shasum -a 256 -c "$archive.sha256"
