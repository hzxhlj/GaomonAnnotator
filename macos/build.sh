#!/bin/bash
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${1:-$ROOT/macos/build}"
APP="$OUT/GaomonAnnotator.app"

if [[ "$(uname -s)" != "Darwin" ]]; then
  echo "This build must run on macOS (AppKit is required)." >&2
  exit 1
fi

TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS"
cp "$ROOT/macos/Info.plist" "$APP/Contents/Info.plist"
swiftc -O -target arm64-apple-macos12.0 -framework AppKit "$ROOT/macos/main.swift" -o "$TMP_DIR/GaomonAnnotator-arm64"
swiftc -O -target x86_64-apple-macos12.0 -framework AppKit "$ROOT/macos/main.swift" -o "$TMP_DIR/GaomonAnnotator-x86_64"
lipo -create "$TMP_DIR/GaomonAnnotator-arm64" "$TMP_DIR/GaomonAnnotator-x86_64" \
  -output "$APP/Contents/MacOS/GaomonAnnotator"
chmod +x "$APP/Contents/MacOS/GaomonAnnotator"
# Ad-hoc signature allows local launch; distribution/notarization requires a Developer ID certificate.
codesign --force --deep --sign - "$APP"
lipo -info "$APP/Contents/MacOS/GaomonAnnotator"
echo "Built universal app: $APP"
