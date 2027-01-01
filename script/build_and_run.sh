#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
app="$PWD/dist/IPv6 Check.app"
bin="$app/Contents/MacOS/IPv6Check"
mkdir -p "$app/Contents/MacOS" .build/native-modules
if [[ "${1:-}" != --package ]] && pgrep -f "^$bin" >/dev/null; then
  echo "Quit IPv6 Check first so you can decide whether to restore IPv6."
  exit 1
fi
for arch in arm64 x86_64; do
  swiftc -swift-version 5 -O -parse-as-library -target "$arch-apple-macosx13.0" \
    -module-cache-path .build/native-modules Sources/IPv6Check/*.swift -o ".build/IPv6Check-$arch"
done
lipo -create .build/IPv6Check-arm64 .build/IPv6Check-x86_64 -output "$bin"
cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
<key>CFBundleExecutable</key><string>IPv6Check</string>
<key>CFBundleIdentifier</key><string>io.github.mengxunlingxue.ipv6-check</string>
<key>CFBundleName</key><string>IPv6 Check</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>0.1.0</string>
<key>CFBundleVersion</key><string>1</string>
<key>LSMinimumSystemVersion</key><string>13.0</string>
<key>NSPrincipalClass</key><string>NSApplication</string>
<key>CFBundleLocalizations</key><array><string>en</string><string>zh-Hans</string></array>
</dict></plist>
PLIST
codesign --force --sign - "$app"
codesign --verify --strict --all-architectures "$app"
ditto -c -k --keepParent "$app" dist/IPv6Check-macOS.zip
if [[ "${1:-}" != --package ]]; then
  /usr/bin/open -n "$app"
fi
