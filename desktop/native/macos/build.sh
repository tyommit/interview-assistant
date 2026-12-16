#!/bin/bash
set -euo pipefail

if [[ $# != 2 || -z "${1:-}" || ( "$2" != arm64 && "$2" != x86_64 ) ]]; then
    echo "Usage: bash build.sh OUTPUT_PATH arm64|x86_64" >&2
    exit 64
fi

src="$(cd "$(dirname "$0")" && pwd)"
mkdir -p "$(dirname "$1")"
xcrun --sdk macosx swiftc -swift-version 5 -O -target "$2-apple-macosx13.0" \
    -framework AppKit -framework AVFoundation -framework CoreMedia -framework ScreenCaptureKit \
    "$src/main.swift" "$src/PCMEncoder.swift" "$src/Sources.swift" "$src/SelfTest.swift" \
    -o "$1"
