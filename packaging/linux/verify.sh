#!/usr/bin/env bash
# Checks a built AppImage (docs/adr/0031): its contents for any architecture, read without running it; then the app
# itself under a virtual X server, only where Docker runs that architecture natively (arm64 on Apple silicon).
#   packaging/linux/verify.sh [x64|arm64]
set -euo pipefail

arch="${1:-arm64}"
repo="$(cd "$(dirname "$0")/../.." && pwd)"
version="$("$repo/packaging/version.sh")"
appimage="$repo/artifacts/packages/TekiumCommander-$version-linux-$arch.AppImage"
check="$repo/artifacts/linux/$arch/check"
vpk_version="$(python3 -I -c 'import json,sys; print(json.load(open(sys.argv[1]))["tools"]["vpk"]["version"])' "$repo/dotnet-tools.json")"

[[ -f "$appimage" ]] || { echo "verify.sh: build it first: packaging/linux/build.sh $arch" >&2; exit 1; }
rm -rf "$check"
mkdir -p "$check/home"

# Contents: the squashfs starts where the runtime's ELF ends (after its section headers).
offset="$(python3 -I - "$appimage" <<'PY'
import struct, sys
data = open(sys.argv[1], "rb").read(64)
shoff, = struct.unpack_from("<Q", data, 0x28)
shentsize, shnum = struct.unpack_from("<HH", data, 0x3A)
print(shoff + shentsize * shnum)
PY
)"
docker run --rm --name "tekium-linux-contents-$arch" -v "$appimage:/app.AppImage:ro" "tekium-linux-pack:$vpk_version" bash -c "
  set -euo pipefail
  unsquashfs -q -o $offset -d /tmp/root /app.AppImage >/dev/null
  cd /tmp/root
  echo 'desktop entry:'; grep -E '^(Name|Exec|Icon|Categories)=' *.desktop | sed 's/^/  /'
  echo \"icon: \$(ls *.png)\"
  app=\"\$(dirname \"\$(find . -name TekiumCommander -type f -perm -u+x | head -1)\")\"
  for f in lang/es.po plugins/archives plugins/archives/SharpCompress.dll plugins/sftp plugins/text-viewer plugins/image-viewer plugins/pdf-viewer plugins/pdf-viewer/libpdfium.so plugins/docx-viewer plugins/xlsx-viewer plugins/pptx-viewer plugins/markdown-viewer plugins/markdown-viewer/Markdig.dll licenses/OpenMono-OFL.txt licenses/PDFium.txt licenses/TekiumCommander-MIT.txt licenses/Velopack-MIT.txt licenses/SharpCompress-MIT.txt licenses/Markdig-BSD-2.txt; do
    [[ -e \"\$app/\$f\" ]] || { echo \"verify.sh: the AppImage lacks \$f\" >&2; exit 1; }
  done
  echo 'contents: lang, plugins, licenses'"

native="$(docker version --format '{{.Server.Arch}}')"
if [[ "$native" != "$([[ "$arch" == x64 ]] && echo amd64 || echo arm64)" ]]; then
  echo "verify.sh: Docker here runs $native, so the $arch AppImage is checked by contents only, not run"
  exit 0
fi

# Running: read-only, a plain Debian with only what a desktop has; Spanish catalog, plugins, a zip opened.
(cd "$repo/lang" && zip -q "$check/sample.zip" en.po es.po)
docker build -q -t tekium-linux-verify -f "$repo/packaging/linux/verify.Dockerfile" "$repo/packaging/linux" >/dev/null
docker run --rm --name "tekium-linux-verify-$arch" \
  -v "$appimage:/app/TekiumCommander.AppImage:ro" -v "$check:/check" -e HOME=/check/home \
  -e APPIMAGE_EXTRACT_AND_RUN=1 -e TEKIUM_EXIT_AFTER_FIRST_RENDER=1 -e TEKIUM_TRACE_ARCHIVE=/check/sample.zip \
  tekium-linux-verify bash -c '
    set -euo pipefail
    cd /tmp
    for lang in en_US.UTF-8 es_ES.UTF-8; do
      LANG=$lang timeout 120 xvfb-run -a /app/TekiumCommander.AppImage /usr/share > "/check/run-$lang.txt" 2>&1 || true
      grep -E "startup" "/check/run-$lang.txt" | sed "s/^/  $lang: /"
      grep -q "first-render" "/check/run-$lang.txt" || { echo "verify.sh: no first frame with $lang" >&2; cat "/check/run-$lang.txt" >&2; exit 1; }
      grep -q "plugins 2 loaded" "/check/run-$lang.txt" || { echo "verify.sh: plugins did not load with $lang" >&2; exit 1; }
      grep -q "archive enter->render" "/check/run-$lang.txt" || { echo "verify.sh: the zip did not open with $lang" >&2; exit 1; }
    done
    grep -q "language es" /check/run-es_ES.UTF-8.txt || { echo "verify.sh: the Spanish catalog was not found" >&2; exit 1; }
    [[ -z "$(find /check/home -mindepth 1 | head -1)" ]] || { echo "verify.sh: the app wrote to the data folder" >&2; exit 1; }
    echo "data folder: untouched"'
