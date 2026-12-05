#!/usr/bin/env bash
# macOS app with Velopack, one per architecture, signed ad hoc (docs/adr/0034). Run on a Mac.
#   packaging/macos/build.sh [arm64|x64]      (default: this machine's)
# Output: artifacts/packages/TekiumCommander-<version>-macos-<arch>.zip (the .app, to drag anywhere) and .pkg (the
# installer), and the Velopack release (full package and feed files) in artifacts/macos/<arch>/releases.
set -euo pipefail

arch="${1:-$(uname -m)}"
case "$arch" in
  arm64) ;;
  x64 | x86_64) arch=x64 ;;
  *) echo "build.sh: architecture must be x64 or arm64, not '$arch'" >&2; exit 2 ;;
esac

repo="$(cd "$(dirname "$0")/../.." && pwd)"
here="$repo/packaging/macos"
host="$repo/src/Tekium.Commander.Host/Tekium.Commander.Host.csproj"
# Release from the csproj, commit count as the third number; TEKIUM_VERSION packs another (docs/adr/0032, 0046).
version="$("$repo/packaging/version.sh")"
# TEKIUM_FEED_URL builds in where updates come from (https only, docs/adr/0032); without it the app never looks.
feed=()
if [[ -n "${TEKIUM_FEED_URL:-}" ]]; then
  [[ "$TEKIUM_FEED_URL" == https://* ]] || { echo "build.sh: TEKIUM_FEED_URL must be https" >&2; exit 2; }
  feed=("-p:TekiumUpdateFeed=$TEKIUM_FEED_URL")
fi
work="$repo/artifacts/macos/$arch"
publish="$work/publish"
releases="$work/releases"
packages="$repo/artifacts/packages"

# The releases stay: vpk reads the previous ones to make deltas and the feed that lists them all.
# Packing a version the folder already has (a rebuild while developing) starts the folder over: vpk refuses it.
if compgen -G "$releases/*-$version-osx-$arch-full.nupkg" >/dev/null; then
  echo "build.sh: $version is already in $releases: starting that folder over (older releases go)"
  rm -rf "$releases"
fi
rm -rf "$publish" "$work/inside" "$work/TekiumCommander.iconset"
mkdir -p "$packages" "$work"
cd "$repo"
dotnet tool restore >/dev/null

# The composite R2R publish (D7), never a build.
dotnet publish "$host" -c Release -r "osx-$arch" -o "$publish" -p:TekiumVersion="$version" ${feed[@]+"${feed[@]}"} -v quiet -nologo

# What the app looks for next to itself (docs/adr/0025), and the licenses that travel with it (docs/adr/0027, 0030).
for required in TekiumCommander lang/es.po plugins/archives plugins/archives/SharpCompress.dll plugins/sftp plugins/text-viewer plugins/image-viewer plugins/pdf-viewer plugins/pdf-viewer/libpdfium.dylib plugins/docx-viewer plugins/xlsx-viewer plugins/pptx-viewer licenses/OpenMono-OFL.txt licenses/PDFium.txt licenses/Velopack-MIT.txt licenses/SharpCompress-MIT.txt; do
  if [[ ! -e "$publish/$required" ]]; then
    echo "build.sh: publish output lacks $required" >&2
    exit 1
  fi
done

# Info.plist (docs/adr/0025 §3) with this version; vpk builds the bundle around publish/ with it.
sed "s/@VERSION@/$version/g" "$here/Info.plist" > "$work/Info.plist"
plutil -lint -s "$work/Info.plist"

# The icon, from the padded macOS series of assets/icons/png/macos (packaging/icons/render.sh).
iconset="$work/TekiumCommander.iconset"
mkdir -p "$iconset"
for size in 16 32 128 256 512; do
  cp "$repo/assets/icons/png/macos/icon-$size.png" "$iconset/icon_${size}x${size}.png"
  cp "$repo/assets/icons/png/macos/icon-$((size * 2)).png" "$iconset/icon_${size}x${size}@2x.png"
done
iconutil -c icns "$iconset" -o "$work/TekiumCommander.icns"
rm -rf "$iconset"

# Deltas against the previous release need zstd; without it only the full package is made (docs/adr/0032).
delta=()
if ! command -v zstd >/dev/null; then
  delta=(--delta None)
  echo "build.sh: no zstd here: full package only, no delta"
fi
# Signed ad hoc ("-"), deep, with the hardened runtime and the entitlements of docs/adr/0025 §3. The pack id and the
# channel per architecture as on Windows and Linux (docs/adr/0030, 0031); the bundle id is in Info.plist.
dotnet vpk "[osx]" pack ${delta[@]+"${delta[@]}"} \
  --packId TekiumCommander \
  --packVersion "$version" \
  --packDir "$publish" \
  --mainExe TekiumCommander \
  --packTitle TekiumCommander \
  --packAuthors Tekium \
  --plist "$work/Info.plist" \
  --icon "$work/TekiumCommander.icns" \
  --signAppIdentity - \
  --signEntitlements "$here/TekiumCommander.entitlements" \
  --runtime "osx-$arch" \
  --channel "osx-$arch" \
  --outputDir "$releases"

portable="$releases/TekiumCommander-osx-$arch-Portable.zip"
setup="$releases/TekiumCommander-osx-$arch-Setup.pkg"

# What the user unzips: sealed whole, with what the app looks for, at this version. ditto keeps the extended
# attributes where codesign keeps the signatures of what is not code.
inside="$work/inside"
mkdir -p "$inside"
ditto -x -k "$portable" "$inside"
app="$inside/TekiumCommander.app"
codesign --verify --deep --strict "$app"
for required in TekiumCommander UpdateMac lang/es.po plugins/archives plugins/archives/SharpCompress.dll plugins/sftp plugins/text-viewer plugins/image-viewer plugins/pdf-viewer plugins/pdf-viewer/libpdfium.dylib plugins/docx-viewer plugins/xlsx-viewer plugins/pptx-viewer licenses/OpenMono-OFL.txt licenses/PDFium.txt licenses/Velopack-MIT.txt licenses/SharpCompress-MIT.txt; do
  if [[ ! -e "$app/Contents/MacOS/$required" ]]; then
    echo "build.sh: the app lacks Contents/MacOS/$required" >&2
    exit 1
  fi
done
[[ -e "$app/Contents/Resources/TekiumCommander.icns" ]] || { echo "build.sh: the app lacks its icon" >&2; exit 1; }
bundled="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$app/Contents/Info.plist")"
[[ "$bundled" == "$version" ]] || { echo "build.sh: the app says $bundled, not $version" >&2; exit 1; }

# Copied as they are: zip again with plain zip and the signatures kept in extended attributes are lost.
name="TekiumCommander-$version-macos-$arch"
# Only the latest build of each architecture stays: an older one beside it is easy to hand out by mistake.
rm -f "$packages"/TekiumCommander-*-macos-"$arch".zip "$packages"/TekiumCommander-*-macos-"$arch".pkg
cp "$portable" "$packages/$name.zip"
cp "$setup" "$packages/$name.pkg"
echo "build.sh: $packages/$name.zip ($(du -h "$packages/$name.zip" | cut -f1 | tr -d ' '))"
echo "build.sh: $packages/$name.pkg ($(du -h "$packages/$name.pkg" | cut -f1 | tr -d ' '))"
