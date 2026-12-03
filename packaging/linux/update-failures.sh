#!/usr/bin/env bash
# What the real updater does when the feed fails (docs/adr/0032), in a container: a folder that is not there, a port
# that refuses, a feed that does not parse, and an AppImage the user cannot write. Each must leave the app running,
# say so in Settings' status, record no check, and never end in an unhandled exception.
#   packaging/linux/update-failures.sh <version packed> [arm64]
set -euo pipefail

version="${1:?the version to run, already packed}"
arch="${2:-arm64}"
repo="$(cd "$(dirname "$0")/../.." && pwd)"
appimage="$repo/artifacts/packages/TekiumCommander-$version-linux-$arch.AppImage"
releases="$repo/artifacts/linux/$arch/releases"
check="$repo/artifacts/linux/$arch/update-failures"
rm -rf "$check"
mkdir -p "$check/corrupt"
echo '{ "Assets": [ { "Version": ' > "$check/corrupt/releases.linux-$arch.json"

docker build -q -t tekium-linux-verify -f "$repo/packaging/linux/verify.Dockerfile" "$repo/packaging/linux" >/dev/null
docker build -q -t tekium-linux-update -f "$repo/packaging/linux/update.Dockerfile" "$repo/packaging/linux" >/dev/null
for case in missing refused corrupt readonly; do
  case "$case" in
    missing) feed=/nowhere ;;
    refused) feed=http://127.0.0.1:9/feed ;;
    corrupt) feed=/check/corrupt ;;
    readonly) feed=/feed ;;
  esac
  mkdir -p "$check/$case/home"
  docker run --rm --name "tekium-linux-failures-$arch" \
    -v "$appimage:/in/app.AppImage:ro" -v "$releases:/feed:ro" -v "$check:/check" \
    -e HOME="/check/$case/home" -e APPIMAGE_EXTRACT_AND_RUN=1 -e TEKIUM_UPDATE_FEED="$feed" -e CASE="$case" \
    tekium-linux-update bash -c '
      set -uo pipefail
      mkdir -p /opt/app && cp /in/app.AppImage /opt/app/TekiumCommander.AppImage
      # Read-only as in a folder of root: the user may run it, not replace it.
      [[ "$CASE" == readonly ]] && { chmod 555 /opt/app; chmod 555 /opt/app/TekiumCommander.AppImage; useradd -m u; }
      Xvfb :99 -screen 0 1280x800x24 >/dev/null 2>&1 & export DISPLAY=:99; sleep 1; cd /tmp
      run=(); [[ "$CASE" == readonly ]] && run=(runuser -u u --preserve-environment --)
      "${run[@]}" /opt/app/TekiumCommander.AppImage /usr/share > "/check/$CASE/app.txt" 2>&1 &
      sleep 20
      if [[ "$CASE" == readonly ]]; then
        xwd -root -silent | convert xwd:- "/check/$CASE/ready.png"
        xdotool mousemove --sync 1222 750 click 1
        sleep 15
        xwd -root -silent | convert xwd:- "/check/$CASE/after.png"
      fi
      alive="$(pgrep -f "TekiumCommander.AppImage" >/dev/null && echo running || echo ended)"
      crash="$(grep -c "Unhandled" "/check/$CASE/app.txt")"
      record="$(ls "/check/$CASE/home/.local/share/TekiumCommander/last-update-check" 2>/dev/null && echo recorded || echo none)"
      echo "$CASE: app $alive; unhandled $crash; check $record"
      [[ "$CASE" == readonly ]] && grep -h -i -E "error|fail|denied" /tmp/velopack_TekiumCommander.log 2>/dev/null | head -4
      true'
done
