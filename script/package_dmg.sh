#!/bin/bash
# Build a portable, signed disk image from an already notarized, stapled app.
set -euo pipefail
cd "$(dirname "$0")/.."
: "${SIGN_IDENTITY:?Set SIGN_IDENTITY to a Developer ID Application identity}"
app="${1:-$PWD/dist/IPv6 Check.app}"
info="$app/Contents/Info.plist"
version=$(plutil -extract CFBundleShortVersionString raw "$info")
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
[[ "$(plutil -extract CFBundleIdentifier raw "$info")" == io.github.mengxunlingxue.ipv6-check ]]
target="$PWD/dist/v$version/IPv6Check-macOS.dmg"
if [[ -e "$target" ]]; then
  echo "Refusing to replace $target. Reuse it for notarization or move it aside." >&2
  exit 1
fi
codesign --verify --strict --all-architectures --deep "$app"
xcrun stapler validate "$app"
spctl --assess --type execute --verbose=2 "$app"

mkdir -p "$PWD/.build" "$(dirname "$target")"
work=$(mktemp -d "$PWD/.build/image.XXXXXXXX")
trap 'rm -rf "$work"' EXIT
stage="$work/IPv6 Check"
mkdir "$stage"
ditto "$app" "$stage/IPv6 Check.app"
cp "$app/Contents/Resources/AppIcon.icns" "$stage/.VolumeIcon.icns"
SetFile -a C "$stage"
if diskutil image create from --help >/dev/null 2>&1; then
  diskutil image create from --format UDZO --volumeName "IPv6 Check" "$stage" "$work/app.dmg"
else
  hdiutil create -fs HFS+ -format UDZO -volname "IPv6 Check" -srcfolder "$stage" "$work/app.dmg"
fi
codesign --sign "$SIGN_IDENTITY" --timestamp --identifier io.github.mengxunlingxue.ipv6-check.dmg "$work/app.dmg"
codesign --verify --strict --verbose=2 "$work/app.dmg"
mv "$work/app.dmg" "$target"
echo "Signed image ready for notarization: $target"
