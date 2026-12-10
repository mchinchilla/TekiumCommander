#!/bin/bash
# Rasterizes assets/icons/icon.svg to assets/icons/png/ (docs/adr/0025 §1). macOS only: AppKit renders the SVG, with
# transparent corners (rasterize.swift).
# Run after changing an SVG, and commit the PNGs with it: Linux and Windows packaging use them without a rasterizer.
set -euo pipefail

root="$(cd "$(dirname "$0")/../.." && pwd)"
icons="$root/assets/icons"
out="$icons/png"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

if ! command -v swiftc >/dev/null; then
  echo "render.sh: needs macOS with the Swift compiler (xcode-select --install)" >&2
  exit 1
fi

swiftc -O "$root/packaging/icons/rasterize.swift" -o "$work/rasterize"

# render <svg> <size> <output>
render() {
  "$work/rasterize" "$1" "$2" "$3"
}

# The macOS artwork sits in 824 of 1024 (Apple's icon grid): the same drawing with a wider viewBox.
# 512 * 1024 / 824 = 636.27, so a margin of 62.14 on each side.
padded() {
  local name; name="$(basename "$1")"
  sed 's/viewBox="0 0 512 512"/viewBox="-62.14 -62.14 636.27 636.27"/' "$1" > "$work/padded-$name"
  echo "$work/padded-$name"
}

mkdir -p "$out/macos"
large_padded="$(padded "$icons/icon.svg")"

# One drawing at every size: the > channel still reads at 16 px, and two straight bars looked like a pause button.
for size in 16 24 32 48 64 128 256 512 1024; do
  render "$icons/icon.svg" "$size" "$out/icon-$size.png"
  render "$large_padded" "$size" "$out/macos/icon-$size.png"
done

echo "render.sh: $(ls "$out"/*.png | wc -l | tr -d ' ') PNGs in $out, $(ls "$out"/macos/*.png | wc -l | tr -d ' ') in $out/macos"

# Windows .ico: the PNGs above as they are, one entry each (PNG entries, Windows Vista and later). No rasterizer:
# packaging for Windows reads the committed file (docs/adr/0030).
python3 -I - "$out" "$icons/TekiumCommander.ico" <<'PY'
import struct, sys
out, ico = sys.argv[1], sys.argv[2]
sizes = [16, 24, 32, 48, 64, 128, 256]
images = [open(f"{out}/icon-{s}.png", "rb").read() for s in sizes]
header = struct.pack("<HHH", 0, 1, len(images))
offset = len(header) + 16 * len(images)
entries = b""
for size, data in zip(sizes, images):
    side = 0 if size == 256 else size          # 0 means 256 in the directory
    entries += struct.pack("<BBBBHHII", side, side, 0, 0, 1, 32, len(data), offset)
    offset += len(data)
with open(ico, "wb") as f:
    f.write(header + entries + b"".join(images))
PY
echo "render.sh: $icons/TekiumCommander.ico ($(wc -c < "$icons/TekiumCommander.ico" | tr -d ' ') bytes)"
