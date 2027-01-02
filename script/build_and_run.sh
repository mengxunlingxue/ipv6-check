#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
app="$PWD/dist/IPv6 Check.app"
bin="$app/Contents/MacOS/IPv6Check"
icons=".build/AppIcon.iconset"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" .build/native-modules "$icons"
if [[ "${1:-}" != --package ]] && pgrep -f "^$bin" >/dev/null; then
  echo "Quit IPv6 Check first so you can decide whether to restore IPv6."
  exit 1
fi
for size in 16 32 128 256 512; do
  for scale in 1 2; do
    pixels=$((size * scale))
    suffix=""
    if [[ "$scale" == 2 ]]; then suffix="@2x"; fi
    sips -z "$pixels" "$pixels" Resources/AppIcon.png \
      --out "$icons/icon_${size}x${size}${suffix}.png" >/dev/null
  done
done
iconutil -c icns "$icons" -o "$app/Contents/Resources/AppIcon.icns"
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
<key>CFBundleIconFile</key><string>AppIcon.icns</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>0.2.3</string>
<key>CFBundleVersion</key><string>5</string>
<key>LSMinimumSystemVersion</key><string>13.0</string>
<key>NSPrincipalClass</key><string>NSApplication</string>
<key>CFBundleLocalizations</key><array><string>en</string><string>zh-Hans</string></array>
</dict></plist>
PLIST
if [[ -n "${SIGN_IDENTITY:-}" ]]; then
  codesign --force --options runtime --timestamp --sign "$SIGN_IDENTITY" "$app"
else
  codesign --force --sign - "$app"
fi
codesign --verify --strict --all-architectures "$app"
if [[ "${1:-}" == --package ]]; then
  # The ZIP is only a transport for the app's notarization, never a release asset.
  ditto -c -k --keepParent "$app" .build/IPv6Check-notary.zip
else
  /usr/bin/open -n "$app"
fi
