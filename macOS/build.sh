#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p build
tmp=$(mktemp -d "$PWD/build/.pack.XXXXXX")
trap 'rm -rf "$tmp"' EXIT
app="$tmp/Orbit.app"
exe="$app/Contents/MacOS/Orbit"
icons="$tmp/Orbit.iconset"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$icons" "$tmp/home" "$tmp/codex/sessions"
plutil -lint Info.plist
cp Info.plist "$app/Contents/"

# Orbit.ico has one PNG after its 6-byte header and 16-byte directory entry.
tail -c +23 ../Orbit.ico > "$tmp/logo.png"
for size in 16 32 128 256 512; do
    sips -z "$size" "$size" "$tmp/logo.png" --out "$icons/icon_${size}x${size}.png" >/dev/null
    sips -z "$((2*size))" "$((2*size))" "$tmp/logo.png" --out "$icons/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$icons" -o "$app/Contents/Resources/Orbit.icns"

for arch in arm64 x86_64; do
    xcrun --sdk macosx swiftc -swift-version 5 -parse-as-library -O -module-name Orbit \
        -target "$arch-apple-macosx13.0" -module-cache-path "$tmp/modules" \
        -file-prefix-map "$PWD=." Sources/*.swift -o "$tmp/$arch"
done
xcrun lipo -create "$tmp/arm64" "$tmp/x86_64" -output "$exe"
xcrun lipo "$exe" -verify_arch arm64 x86_64
if LC_ALL=C grep -aFq "$PWD" "$exe"; then
    echo "Build path embedded in executable" >&2
    exit 1
fi
codesign --force --sign - --timestamp=none "$app"
codesign --verify --strict --verbose "$app"
HOME="$tmp/home" CFFIXED_USER_HOME="$tmp/home" CODEX_HOME="$tmp/codex" "$exe" --smoke-test
ditto -c -k --keepParent "$app" "$tmp/Orbit-Mac.zip"

# Never merge an older bundle into a signed build.
if [[ -e build/Orbit.app || -e build/Orbit-Mac.zip ]]; then
    previous=$(mktemp -d "$PWD/build/previous.XXXXXX")
    for item in build/Orbit.app build/Orbit-Mac.zip; do
        if [[ -e "$item" ]]; then mv "$item" "$previous/"; fi
    done
fi
mv "$app" "$tmp/Orbit-Mac.zip" build/
echo "Built macOS/build/Orbit-Mac.zip (arm64 + x86_64, ad hoc signature)"
