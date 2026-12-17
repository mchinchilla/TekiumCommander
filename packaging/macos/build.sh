#!/usr/bin/env bash
# macOS app with Velopack, one per architecture (docs/adr/0034, 0049). Run on a Mac. Signed ad hoc, or with Developer ID
# and notarized when the environment names the identities (docs/adr/0066):
#   TEKIUM_MAC_SIGN_APP      "Developer ID Application: <name> (<team>)", in a keychain on the search list
#   TEKIUM_MAC_SIGN_INSTALL  "Developer ID Installer: <name> (<team>)"
#   TEKIUM_MAC_NOTARY        a notarytool keychain profile (xcrun notarytool store-credentials); needs the two above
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
# Developer ID or ad hoc, all or nothing: a half-signed release would pass here and fail on the user's Mac.
sign_app="${TEKIUM_MAC_SIGN_APP:-}"
sign_install="${TEKIUM_MAC_SIGN_INSTALL:-}"
notary="${TEKIUM_MAC_NOTARY:-}"
signing=()
if [[ -n "$sign_app$sign_install$notary" ]]; then
  [[ -n "$sign_app" && -n "$sign_install" && -n "$notary" ]] \
    || { echo "build.sh: TEKIUM_MAC_SIGN_APP, TEKIUM_MAC_SIGN_INSTALL and TEKIUM_MAC_NOTARY go together" >&2; exit 2; }
  signing=(--signAppIdentity "$sign_app" --signInstallIdentity "$sign_install" --notaryProfile "$notary")
  echo "build.sh: signing with $sign_app, notarizing with profile $notary"
else
  signing=(--signAppIdentity -)
  echo "build.sh: no Developer ID in the environment: signed ad hoc, not notarized"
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
rm -rf "$publish" "$work/inside" "$work/TekiumCommander.iconset" "$work/TekiumCommander.app"
mkdir -p "$packages" "$work"
cd "$repo"
dotnet tool restore >/dev/null

# The composite R2R publish (D7), never a build.
dotnet publish "$host" -c Release -r "osx-$arch" -o "$publish" -p:TekiumVersion="$version" ${feed[@]+"${feed[@]}"} -v quiet -nologo

# What the app looks for next to itself (docs/adr/0025), and the licenses that travel with it (docs/adr/0027, 0030).
for required in TekiumCommander lang/es.po plugins/archives plugins/archives/SharpCompress.dll plugins/sftp plugins/text-viewer plugins/image-viewer plugins/pdf-viewer plugins/pdf-viewer/libpdfium.dylib plugins/docx-viewer plugins/xlsx-viewer plugins/pptx-viewer plugins/markdown-viewer plugins/markdown-viewer/Markdig.dll licenses/OpenMono-OFL.txt licenses/PDFium.txt licenses/TekiumCommander-MIT.txt licenses/Velopack-MIT.txt licenses/SharpCompress-MIT.txt licenses/Markdig-BSD-2.txt; do
  if [[ ! -e "$publish/$required" ]]; then
    echo "build.sh: publish output lacks $required" >&2
    exit 1
  fi
done

# The bundle, built here and handed to vpk as it is (docs/adr/0049). Only the app host is in Contents/MacOS, with two
# links the .NET host follows to its own folder: anything else there that is not code gets its signature in extended
# attributes, which a zip carries as __MACOSX/._ entries and an update loses. In Resources, the seal covers all of it
# in _CodeSignature/CodeResources.
bundle="$work/TekiumCommander.app"
mkdir -p "$bundle/Contents/MacOS" "$bundle/Contents/Resources"
cp -Rp "$publish/." "$bundle/Contents/Resources/"
mv "$bundle/Contents/Resources/TekiumCommander" "$bundle/Contents/MacOS/TekiumCommander"
ln -s ../Resources/TekiumCommander.dll "$bundle/Contents/MacOS/TekiumCommander.dll"
ln -s ../Resources/libhostfxr.dylib "$bundle/Contents/MacOS/libhostfxr.dylib"
# Nothing the Finder or a volume left (docs/adr/0047): it would be sealed into the app, and shipped.
find "$bundle" \( -name .DS_Store -o -name '._*' -o -name __MACOSX \) -prune -exec rm -rf {} +

# Info.plist (docs/adr/0025 §3) with this version.
sed "s/@VERSION@/$version/g" "$here/Info.plist" > "$bundle/Contents/Info.plist"
plutil -lint -s "$bundle/Contents/Info.plist"

# The icon, from the padded macOS series of assets/icons/png/macos (packaging/icons/render.sh).
iconset="$work/TekiumCommander.iconset"
mkdir -p "$iconset"
for size in 16 32 128 256 512; do
  cp "$repo/assets/icons/png/macos/icon-$size.png" "$iconset/icon_${size}x${size}.png"
  cp "$repo/assets/icons/png/macos/icon-$((size * 2)).png" "$iconset/icon_${size}x${size}@2x.png"
done
iconutil -c icns "$iconset" -o "$bundle/Contents/Resources/TekiumCommander.icns"
rm -rf "$iconset"

# With Developer ID, every Mach-O in Resources signed first, with the hardened runtime and a secure timestamp: codesign
# --deep only reaches code in the bundle's code folders, and Apple refused the native libraries it left in Resources
# (libAvaloniaNative, libpdfium) as "not signed with a valid Developer ID certificate" (docs/adr/0066). Those already
# signed by Microsoft's Developer ID get ours too: one team signs all that ships.
if [[ -n "$sign_app" ]]; then
  machos=()
  while IFS= read -r -d '' candidate; do
    if file -b "$candidate" | grep -q '^Mach-O'; then
      machos+=("$candidate")
    fi
  done < <(find "$bundle/Contents/Resources" -type f -print0)
  echo "build.sh: signing ${#machos[@]} Mach-O files in Resources"
  codesign --force --options runtime --timestamp --sign "$sign_app" "${machos[@]}"
fi

# Deltas against the previous release need zstd; without it only the full package is made (docs/adr/0032).
delta=()
if ! command -v zstd >/dev/null; then
  delta=(--delta None)
  echo "build.sh: no zstd here: full package only, no delta"
fi
# Signed deep, with the hardened runtime and the entitlements of docs/adr/0025 §3: ad hoc, or with Developer ID and then
# notarized and stapled, the app and the .pkg (docs/adr/0066). The pack id and the channel per architecture as on
# Windows and Linux (docs/adr/0030, 0031); the bundle id is in Info.plist.
dotnet vpk "[osx]" pack ${delta[@]+"${delta[@]}"} \
  --packId TekiumCommander \
  --packVersion "$version" \
  --packDir "$bundle" \
  --mainExe TekiumCommander \
  --packTitle TekiumCommander \
  --packAuthors Tekium \
  "${signing[@]}" \
  --signEntitlements "$here/TekiumCommander.entitlements" \
  --runtime "osx-$arch" \
  --channel "osx-$arch" \
  --outputDir "$releases"

portable="$releases/TekiumCommander-osx-$arch-Portable.zip"
setup="$releases/TekiumCommander-osx-$arch-Setup.pkg"

# What the user unzips: sealed whole, with what the app looks for, at this version.
inside="$work/inside"
mkdir -p "$inside"
ditto -x -k "$portable" "$inside"
app="$inside/TekiumCommander.app"
codesign --verify --deep --strict "$app"
# Signed as asked: Gatekeeper takes it as notarized Developer ID, with the ticket stapled for when there is no network.
if [[ -n "$sign_app" ]]; then
  spctl --assess --type execute "$app" || { echo "build.sh: Gatekeeper refuses the app" >&2; exit 1; }
  xcrun stapler validate -q "$app" || { echo "build.sh: the app has no notarization ticket stapled" >&2; exit 1; }
  spctl --assess --type install "$setup" || { echo "build.sh: Gatekeeper refuses the pkg" >&2; exit 1; }
  xcrun stapler validate -q "$setup" || { echo "build.sh: the pkg has no notarization ticket stapled" >&2; exit 1; }
fi
for required in MacOS/TekiumCommander MacOS/UpdateMac MacOS/TekiumCommander.dll MacOS/libhostfxr.dylib; do
  if [[ ! -e "$app/Contents/$required" ]]; then
    echo "build.sh: the app lacks Contents/$required" >&2
    exit 1
  fi
done
for required in TekiumCommander.dll libhostpolicy.dylib lang/es.po plugins/archives plugins/archives/SharpCompress.dll plugins/sftp plugins/text-viewer plugins/image-viewer plugins/pdf-viewer plugins/pdf-viewer/libpdfium.dylib plugins/docx-viewer plugins/xlsx-viewer plugins/pptx-viewer plugins/markdown-viewer plugins/markdown-viewer/Markdig.dll licenses/OpenMono-OFL.txt licenses/PDFium.txt licenses/TekiumCommander-MIT.txt licenses/Velopack-MIT.txt licenses/SharpCompress-MIT.txt licenses/Markdig-BSD-2.txt; do
  if [[ ! -e "$app/Contents/Resources/$required" ]]; then
    echo "build.sh: the app lacks Contents/Resources/$required" >&2
    exit 1
  fi
done
[[ -e "$app/Contents/Resources/TekiumCommander.icns" ]] || { echo "build.sh: the app lacks its icon" >&2; exit 1; }
bundled="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$app/Contents/Info.plist")"
[[ "$bundled" == "$version" ]] || { echo "build.sh: the app says $bundled, not $version" >&2; exit 1; }

# Zipped again without extended attributes: no signature lives in them any more, and vpk's zip carries every one it
# finds (com.apple.provenance, on a Mac where a tool marked the files) as __MACOSX/._ entries. Unzipped with plain
# unzip, as on another system, the app must still verify.
name="TekiumCommander-$version-macos-$arch"
clean="$work/$name.zip"
rm -f "$clean"
(cd "$inside" && ditto -c -k --norsrc --noextattr --noacl --keepParent TekiumCommander.app "$clean")
check="$work/check"
rm -rf "$check"
mkdir -p "$check"
unzip -q "$clean" -d "$check"
codesign --verify --deep --strict "$check/TekiumCommander.app"
if [[ -n "$sign_app" ]]; then
  xcrun stapler validate -q "$check/TekiumCommander.app" || { echo "build.sh: the zip lost the app's ticket" >&2; exit 1; }
fi
rm -rf "$check"
if zipinfo -1 "$clean" | grep -E '(^|/)(__MACOSX|\.DS_Store|\._[^/]*)(/|$)'; then
  echo "build.sh: the zip carries macOS metadata" >&2
  exit 1
fi
if pkgutil --payload-files "$setup" | grep -E '(^|/)(__MACOSX|\.DS_Store)(/|$)'; then
  echo "build.sh: the pkg carries macOS metadata" >&2
  exit 1
fi
# A ._ in the pkg's payload is how it carries a file's extended attributes: the installer puts them back as attributes,
# never as files. Said, not refused: where the build runs decides whether there are any (docs/adr/0049).
carried="$(pkgutil --payload-files "$setup" | grep -cE '(^|/)\._[^/]*$' || true)"
if [[ "$carried" != 0 ]]; then
  echo "build.sh: the pkg carries extended attributes of $carried files (com.apple.provenance where a tool marked them)"
fi

# Only the latest build of each architecture stays: an older one beside it is easy to hand out by mistake.
rm -f "$packages"/TekiumCommander-*-macos-"$arch".zip "$packages"/TekiumCommander-*-macos-"$arch".pkg
mv "$clean" "$packages/$name.zip"
cp "$setup" "$packages/$name.pkg"
echo "build.sh: $packages/$name.zip ($(du -h "$packages/$name.zip" | cut -f1 | tr -d ' '))"
echo "build.sh: $packages/$name.pkg ($(du -h "$packages/$name.pkg" | cut -f1 | tr -d ' '))"
