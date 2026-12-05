#!/usr/bin/env bash
# Prints the version to pack (docs/adr/0046): the release, Major.Minor, from the Host's csproj, and the commit count as
# the third number, so every commit on main is a higher version than the one before. TEKIUM_VERSION replaces it (an
# update to test against, docs/adr/0032).
#   packaging/version.sh   →   0.5.87
set -euo pipefail

if [[ -n "${TEKIUM_VERSION:-}" ]]; then
  echo "$TEKIUM_VERSION"
  exit 0
fi

repo="$(cd "$(dirname "$0")/.." && pwd)"
release="$(sed -n 's:.*<TekiumRelease>\(.*\)</TekiumRelease>.*:\1:p' "$repo/src/Tekium.Commander.Host/Tekium.Commander.Host.csproj" | head -1 | tr -d '\r')"
if [[ -z "$release" ]]; then
  echo "version.sh: no <TekiumRelease> in the Host's csproj" >&2
  exit 1
fi
if [[ "$(git -C "$repo" rev-parse --is-shallow-repository)" == true ]]; then
  echo "version.sh: a shallow clone cannot count its commits: fetch the whole history first" >&2
  exit 1
fi

echo "$release.$(git -C "$repo" rev-list --count HEAD)"
