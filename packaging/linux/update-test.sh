#!/usr/bin/env bash
# An installed copy updating itself end to end (docs/adr/0032), in a container: the old AppImage, writable as a
# user's would be, finds the new version in the releases folder, downloads it, shows its strip, and installs it when
# closed with F10 ("close"), or at once with its Restart now button ("restart"), which opens the new version where
# the left panel was. Native architecture only (arm64 on Apple silicon).
#   packaging/linux/build.sh arm64 && TEKIUM_VERSION=<newer> packaging/linux/build.sh arm64
#   packaging/linux/update-test.sh <old version> [close|restart] [arm64]
set -euo pipefail

old="${1:?the version to start from, already packed}"
mode="${2:-close}"
arch="${3:-arm64}"
repo="$(cd "$(dirname "$0")/../.." && pwd)"
appimage="$repo/artifacts/packages/TekiumCommander-$old-linux-$arch.AppImage"
releases="$repo/artifacts/linux/$arch/releases"
check="$repo/artifacts/linux/$arch/update-check"

[[ -f "$appimage" ]] || { echo "update-test.sh: pack $old first" >&2; exit 1; }
rm -rf "$check"
mkdir -p "$check/home"

docker build -q -t tekium-linux-verify -f "$repo/packaging/linux/verify.Dockerfile" "$repo/packaging/linux" >/dev/null
docker build -q -t tekium-linux-update -f "$repo/packaging/linux/update.Dockerfile" "$repo/packaging/linux" >/dev/null
docker run --rm --name "tekium-linux-update-$arch" \
  -v "$appimage:/in/old.AppImage:ro" -v "$releases:/feed:ro" -v "$check:/check" \
  -e HOME=/check/home -e APPIMAGE_EXTRACT_AND_RUN=1 -e TEKIUM_UPDATE_FEED=/feed -e "MODE=$mode" \
  tekium-linux-update bash -c '
    set -euo pipefail
    mkdir -p /opt/app && cp /in/old.AppImage /opt/app/TekiumCommander.AppImage
    sha256sum /opt/app/TekiumCommander.AppImage | cut -c1-16 | sed "s/^/before: /"
    Xvfb :99 -screen 0 1280x800x24 >/dev/null 2>&1 &
    export DISPLAY=:99
    sleep 1
    cd /tmp
    /opt/app/TekiumCommander.AppImage /usr/share > /check/app.txt 2>&1 &
    app=$!
    for i in $(seq 1 120); do
      [[ -f /check/home/.local/share/TekiumCommander/last-update-check ]] && break
      sleep 1
    done
    echo "last check: $(cat /check/home/.local/share/TekiumCommander/last-update-check 2>/dev/null || echo none)"
    sleep 15   # the download, a delta of half a megabyte from a local folder
    xwd -root -silent | convert xwd:- /check/ready.png
    window="$(xdotool search --name "^TekiumCommander$" | head -1)"
    if [[ "$MODE" == restart ]]; then
      # The strip'"'"'s button, at the end of the row above the function keys (1280x800 window at the origin).
      xdotool mousemove --sync 1222 750 click 1
    else
      xdotool windowfocus --sync "$window" key F10
    fi
    for i in $(seq 1 30); do kill -0 $app 2>/dev/null || break; sleep 1; done
    kill -0 $app 2>/dev/null && { echo "update-test.sh: the app did not close" >&2; exit 1; }
    # The installer waits for the app to end, then replaces the AppImage.
    for i in $(seq 1 60); do pgrep -f -i "update" >/dev/null || break; sleep 1; done
    sha256sum /opt/app/TekiumCommander.AppImage | cut -c1-16 | sed "s/^/after:  /"
    if [[ "$MODE" == restart ]]; then
      sleep 10
      echo "running again: $(pgrep -a -f "TekiumCommander" | grep -v -e UpdateNix -e pgrep | grep -c . ) process(es); $(pgrep -a -f "TekiumCommander" | grep -o "/usr/share" | head -1)"
      xwd -root -silent | convert xwd:- /check/restarted.png
    fi
    cp /tmp/velopack_TekiumCommander.log /check/velopack.log 2>/dev/null || true
    (cd /tmp && /opt/app/TekiumCommander.AppImage --appimage-extract >/dev/null)
    echo "installed: $(cat /tmp/squashfs-root/usr/bin/sq.version 2>/dev/null | grep -o "<version>[^<]*" | cut -d\> -f2)"
    echo "data folder: $(cd /check/home && find . -type f | sort | tr "\n" " ")"
  '
