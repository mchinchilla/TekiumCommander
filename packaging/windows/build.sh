#!/usr/bin/env bash
# Windows installer and portable zip with Velopack, built on any OS (docs/adr/0030). Not run here: checked by content.
#   packaging/windows/build.sh [x64|arm64]
# Output: artifacts/packages/TekiumCommander-<version>-windows-<arch>-setup.exe and -portable.zip, and the Velopack
# release (full package and feed files) in artifacts/windows/<arch>/releases for when updates come.
set -euo pipefail

arch="${1:-x64}"
case "$arch" in
  x64 | arm64) ;;
  *) echo "build.sh: architecture must be x64 or arm64, not '$arch'" >&2; exit 2 ;;
esac

repo="$(cd "$(dirname "$0")/../.." && pwd)"
host="$repo/src/Tekium.Commander.Host/Tekium.Commander.Host.csproj"
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$host" | head -1)"
icon="$repo/assets/icons/TekiumCommander.ico"
work="$repo/artifacts/windows/$arch"
publish="$work/publish"
releases="$work/releases"
packages="$repo/artifacts/packages"
check_pe=(python3 -I "$repo/packaging/windows/pe-resources.py")

rm -rf "$work"
mkdir -p "$packages"
cd "$repo"
dotnet tool restore >/dev/null

dotnet publish "$host" -c Release -r "win-$arch" -o "$publish" -v quiet -nologo

# What the app looks for next to itself (docs/adr/0025), and the license the font asks for (docs/adr/0027).
for required in TekiumCommander.exe lang/es.po plugins/archives plugins/sftp licenses/OpenMono-OFL.txt licenses/Velopack-MIT.txt; do
  if [[ ! -e "$publish/$required" ]]; then
    echo "build.sh: publish output lacks $required" >&2
    exit 1
  fi
done
"${check_pe[@]}" "$publish/TekiumCommander.exe"

# The pack id is durable: Windows keys the install folder, the uninstall entry and future updates on it.
# Shortcut in the Start menu only: a file manager is opened from there or the taskbar, not from the desktop.
dotnet vpk "[win]" pack \
  --packId TekiumCommander \
  --packVersion "$version" \
  --packDir "$publish" \
  --mainExe TekiumCommander.exe \
  --packTitle TekiumCommander \
  --packAuthors Tekium \
  --icon "$icon" \
  --runtime "win-$arch" \
  --channel "win-$arch" \
  --shortcuts StartMenuRoot \
  --outputDir "$releases"

setup="$(ls "$releases"/*-Setup.exe)"
portable="$(ls "$releases"/*-Portable.zip)"
full="$(ls "$releases"/*-full.nupkg)"

# The installer's own icon, and the app's inside both the portable zip and the package updates would install.
inside="$work/inside"
mkdir -p "$inside/portable" "$inside/full"
unzip -q "$portable" -d "$inside/portable"
unzip -q "$full" -d "$inside/full"
# The portable zip has two: Velopack's launcher at its root and the app in current/. Both are what Explorer shows.
apps=()
while IFS= read -r app; do apps+=("$app"); done < <(find "$inside/portable" "$inside/full" -name TekiumCommander.exe)
if (( ${#apps[@]} < 3 )); then
  echo "build.sh: expected the launcher and the app in the portable zip and the app in the package, found ${#apps[@]}" >&2
  exit 1
fi
"${check_pe[@]}" "$setup" "${apps[@]}"
for tree in portable full; do
  for required in lang/es.po plugins/archives plugins/sftp licenses/OpenMono-OFL.txt licenses/Velopack-MIT.txt; do
    if [[ -z "$(find "$inside/$tree" -path "*/$required" | head -1)" ]]; then
      echo "build.sh: the $tree package lacks $required" >&2
      exit 1
    fi
  done
done

name="TekiumCommander-$version-windows-$arch"
cp "$setup" "$packages/$name-setup.exe"
cp "$portable" "$packages/$name-portable.zip"
echo "build.sh: $packages/$name-setup.exe ($(du -h "$packages/$name-setup.exe" | cut -f1 | tr -d ' '))"
echo "build.sh: $packages/$name-portable.zip ($(du -h "$packages/$name-portable.zip" | cut -f1 | tr -d ' '))"
