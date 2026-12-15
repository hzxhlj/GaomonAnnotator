#!/bin/bash
# 构建通用（arm64 + x86_64）macOS 应用。需要 macOS 与 Xcode Command Line Tools。
# 用法: ./macos/build.sh [输出目录]   默认 macos/build
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${1:-$ROOT/macos/build}"
APP="$OUT/GaomonAnnotator.app"

if [[ "$(uname -s)" != "Darwin" ]]; then
  echo "This build must run on macOS (AppKit is required)." >&2
  exit 1
fi

mkdir -p "$OUT"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS"
cp "$ROOT/macos/Info.plist" "$APP/Contents/Info.plist"

SOURCES=("$ROOT"/macos/*.swift)
echo "Compiling ${#SOURCES[@]} Swift sources..."

compile() {
  local arch="$1"
  local log="$OUT/swiftc-$arch.log"
  local output="$OUT/GaomonAnnotator-$arch"
  if swiftc -O -target "$arch-apple-macos12.0" -framework AppKit \
      "${SOURCES[@]}" -o "$output" >"$log" 2>&1; then
    [[ -s "$log" ]] && cat "$log"
    return 0
  fi
  local status=$?
  cat "$log" >&2
  # 把编译错误转成 GitHub 注解（日志 CDN 不可读时也能拿到错误位置）。
  local emitted=0
  while IFS= read -r line; do
    case "$line" in
      *"error:"*)
        if (( emitted < 20 )); then
          line="${line//'%'/'%25'}"
          line="${line//$'\r'/'%0D'}"
          line="${line//$'\n'/'%0A'}"
          printf '::error title=Swift %s compile::%s\n' "$arch" "$line"
          emitted=$((emitted + 1))
        fi
        ;;
    esac
  done <"$log"
  return "$status"
}

compile arm64
compile x86_64

lipo -create "$OUT/GaomonAnnotator-arm64" "$OUT/GaomonAnnotator-x86_64" \
  -output "$APP/Contents/MacOS/GaomonAnnotator"
chmod +x "$APP/Contents/MacOS/GaomonAnnotator"
# Ad-hoc 签名允许本机启动；分发给其他用户需要 Developer ID 签名与 notarization。
codesign --force --deep --sign - "$APP"
lipo -info "$APP/Contents/MacOS/GaomonAnnotator"
echo "Built universal app: $APP"
