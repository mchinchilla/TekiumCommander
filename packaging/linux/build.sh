#!/usr/bin/env bash
# Linux AppImage with Velopack, packed in a container from any OS with Docker (docs/adr/0031). verify.sh checks it.
#   packaging/linux/build.sh [x64|arm64]
# Output: artifacts/packages/TekiumCommander-<version>-linux-<arch>.AppImage, and the Velopack release (full package
# and feed files) in artifacts/linux/<arch>/releases for when updates come.
set -euo pipefail

arch="${1:-x64}"
case "$arch" in
  x64 | arm64) ;;
  *) echo "build.sh: architecture must be x64 or arm64, not '$arch'" >&2; exit 2 ;;
esac

repo="$(cd "$(dirname "$0")/../.." && pwd)"
host="$repo/src/Tekium.Commander.Host/Tekium.Commander.Host.csproj"
# Release from the csproj, commit count as the third number; TEKIUM_VERSION packs another (docs/adr/0032, 0046).
version="$("$repo/packaging/version.sh")"
# TEKIUM_FEED_URL builds in where updates come from (https only, docs/adr/0032); without it the app never looks.
feed=()
if [[ -n "${TEKIUM_FEED_URL:-}" ]]; then
  [[ "$TEKIUM_FEED_URL" == https://* ]] || { echo "build.sh: TEKIUM_FEED_URL must be https" >&2; exit 2; }
  feed=("-p:TekiumUpdateFeed=$TEKIUM_FEED_URL")
fi
work="$repo/artifacts/linux/$arch"
publish="$work/publish"
releases="$work/releases"
packages="$repo/artifacts/packages"

# The releases stay: vpk reads the previous ones to make deltas and the feed that lists them all.
# Packing a version the folder already has (a rebuild while developing) starts the folder over: vpk refuses it.
if compgen -G "$releases/*-$version-linux-$arch-full.nupkg" >/dev/null; then
  echo "build.sh: $version is already in $releases: starting that folder over (older releases go)"
  rm -rf "$releases"
fi
rm -rf "$publish"
mkdir -p "$packages"
cd "$repo"
dotnet tool restore >/dev/null

dotnet publish "$host" -c Release -r "linux-$arch" -o "$publish" -p:TekiumVersion="$version" ${feed[@]+"${feed[@]}"} -v quiet -nologo

# What the app looks for next to itself (docs/adr/0025), and the licenses that travel with it (docs/adr/0027, 0030).
for required in TekiumCommander lang/es.po plugins/archives plugins/archives/SharpCompress.dll plugins/sftp plugins/text-viewer plugins/image-viewer plugins/pdf-viewer plugins/pdf-viewer/libpdfium.so plugins/docx-viewer plugins/xlsx-viewer plugins/pptx-viewer plugins/markdown-viewer plugins/markdown-viewer/Markdig.dll licenses/OpenMono-OFL.txt licenses/PDFium.txt licenses/TekiumCommander-MIT.txt licenses/Velopack-MIT.txt licenses/SharpCompress-MIT.txt licenses/Markdig-BSD-2.txt; do
  if [[ ! -e "$publish/$required" ]]; then
    echo "build.sh: publish output lacks $required" >&2
    exit 1
  fi
done

# Packed in a container: vpk builds the AppImage with mksquashfs, which macOS does not have (docs/adr/0031).
# Same identity as on Windows (docs/adr/0030): the pack id is durable, one channel per architecture.
# Categories from the freedesktop menu spec: a file manager is a system tool.
# Outside /repo: its global.json asks for the SDK 11, which the image does not have.
vpk_version="$(python3 -I -c 'import json,sys; print(json.load(open(sys.argv[1]))["tools"]["vpk"]["version"])' "$repo/dotnet-tools.json")"
docker build -q --build-arg "VPK_VERSION=$vpk_version" -t "tekium-linux-pack:$vpk_version" "$repo/packaging/linux" >/dev/null
docker run --rm --name "tekium-linux-pack-$arch" -v "$repo:/repo" -w /tmp "tekium-linux-pack:$vpk_version" bash -c "
  set -euo pipefail
  vpk pack \
    --packId TekiumCommander \
    --packVersion '$version' \
    --packDir '/repo/artifacts/linux/$arch/publish' \
    --mainExe TekiumCommander \
    --packTitle TekiumCommander \
    --packAuthors Tekium \
    --icon /repo/assets/icons/png/icon-512.png \
    --categories 'System;FileTools;FileManager' \
    --runtime 'linux-$arch' \
    --channel 'linux-$arch' \
    --outputDir '/repo/artifacts/linux/$arch/releases'"

appimage="$(ls "$releases"/*.AppImage)"
name="TekiumCommander-$version-linux-$arch.AppImage"
# Only the latest build of each architecture stays: an older one beside it is easy to hand out by mistake.
rm -f "$packages"/TekiumCommander-*-linux-"$arch".AppImage
cp "$appimage" "$packages/$name"
chmod +x "$packages/$name"
echo "build.sh: $packages/$name ($(du -h "$packages/$name" | cut -f1 | tr -d ' '))"
