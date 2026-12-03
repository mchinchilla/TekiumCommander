#!/bin/bash
# Builds TekiumCommander.app for one architecture, signs it ad hoc and zips it (docs/adr/0025 §3).
#   packaging/macos/build-app.sh [arm64|x64]      (default: this machine's)
# Output: artifacts/macos/<arch>/TekiumCommander.app and artifacts/packages/TekiumCommander-<version>-macos-<arch>.zip
set -euo pipefail

root="$(cd "$(dirname "$0")/../.." && pwd)"
here="$root/packaging/macos"
arch="${1:-$(uname -m)}"
case "$arch" in
  arm64) rid=osx-arm64 ;;
  x64|x86_64) arch=x64; rid=osx-x64 ;;
  *) echo "build-app.sh: unknown architecture '$arch' (arm64 or x64)" >&2; exit 1 ;;
esac

host="$root/src/Tekium.Commander.Host"
version="$(dotnet msbuild "$host" -getProperty:Version)"
publish="$root/artifacts/publish/$rid"
work="$root/artifacts/macos/$arch"
app="$work/TekiumCommander.app"
package="$root/artifacts/packages/TekiumCommander-$version-macos-$arch.zip"

echo "build-app.sh: TekiumCommander $version, $rid"

# 1. The composite R2R publish (D7), never a build.
rm -rf "$publish"
dotnet publish "$host" -c Release -r "$rid" -o "$publish" -v quiet -nologo

# 2. The bundle: everything publish made goes to MacOS/, where the app looks for lang/ and plugins/.
rm -rf "$work"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp -R "$publish/." "$app/Contents/MacOS/"
sed "s/@VERSION@/$version/g" "$here/Info.plist" > "$app/Contents/Info.plist"
plutil -lint -s "$app/Contents/Info.plist"

# 3. The icon, from the padded macOS series of assets/icons/png/macos (packaging/icons/render.sh).
pngs="$root/assets/icons/png/macos"
iconset="$work/TekiumCommander.iconset"
mkdir -p "$iconset"
for size in 16 32 128 256 512; do
  cp "$pngs/icon-$size.png" "$iconset/icon_${size}x${size}.png"
  cp "$pngs/icon-$((size * 2)).png" "$iconset/icon_${size}x${size}@2x.png"
done
iconutil -c icns "$iconset" -o "$app/Contents/Resources/TekiumCommander.icns"
rm -rf "$iconset"

# 4. Ad hoc signature: every file in MacOS/ but the main executable, Mach-O found by content, then the bundle.
entitlements="$here/entitlements.plist"
while IFS= read -r -d '' file; do
  if file -b "$file" | grep -q '^Mach-O'; then
    codesign --force --options runtime --entitlements "$entitlements" --sign - "$file"
  else
    codesign --force --sign - "$file"   # stored in extended attributes: codesign takes all of MacOS/ for code
  fi
done < <(find "$app/Contents/MacOS" -type f ! -path "$app/Contents/MacOS/TekiumCommander" -print0)
codesign --force --options runtime --entitlements "$entitlements" --sign - "$app"
codesign --verify --deep --strict "$app"

# 5. Zipped by ditto: plain zip loses the signatures kept in extended attributes.
mkdir -p "$(dirname "$package")"
rm -f "$package"
(cd "$work" && ditto -c -k --keepParent TekiumCommander.app "$package")
echo "build-app.sh: $package ($(du -h "$package" | cut -f1))"
