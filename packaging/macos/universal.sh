#!/usr/bin/env bash
# One installer for every Mac (docs/adr/0049): the arm64 and x64 installers of build.sh in one .pkg, which installs the
# one that matches the processor. .NET cannot make one universal binary: ReadyToRun code is per architecture.
#   packaging/macos/universal.sh            (after build.sh arm64 and build.sh x64, at the same version)
# Output: artifacts/packages/TekiumCommander-<version>-macos-universal.pkg. What it installs updates itself on its own
# channel (osx-arm64 or osx-x64), as if installed from its own .pkg. With TEKIUM_MAC_SIGN_INSTALL and TEKIUM_MAC_NOTARY,
# as for build.sh, it is signed with Developer ID, notarized and stapled (docs/adr/0066); without them, unsigned.
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
sign_install="${TEKIUM_MAC_SIGN_INSTALL:-}"
notary="${TEKIUM_MAC_NOTARY:-}"
if [[ -n "$sign_install$notary" && ( -z "$sign_install" || -z "$notary" ) ]]; then
  echo "universal.sh: TEKIUM_MAC_SIGN_INSTALL and TEKIUM_MAC_NOTARY go together" >&2
  exit 2
fi
version="$("$repo/packaging/version.sh")"
packages="$repo/artifacts/packages"
work="$repo/artifacts/macos/universal"
arm="$packages/TekiumCommander-$version-macos-arm64.pkg"
intel="$packages/TekiumCommander-$version-macos-x64.pkg"
for pkg in "$arm" "$intel"; do
  [[ -f "$pkg" ]] || { echo "universal.sh: no $pkg: run packaging/macos/build.sh for both architectures first" >&2; exit 1; }
done

rm -rf "$work"
mkdir -p "$work/components"

# Expanding a component drops its signature: the distribution below is what gets signed and notarized.
# Each component again under its own identifier: one distribution cannot hold two with the same.
for arch in arm64 x64; do
  source="$arm"
  [[ "$arch" == x64 ]] && source="$intel"
  pkgutil --expand "$source" "$work/$arch"
  component="$work/$arch/1.pkg"
  [[ -d "$component" ]] || { echo "universal.sh: $source does not have the layout vpk makes" >&2; exit 1; }
  find "$component" -name '._*' -delete
  sed -i '' "s/identifier=\"com.tekium.commander\"/identifier=\"com.tekium.commander.$arch\"/" "$component/PackageInfo"
  grep -q "identifier=\"com.tekium.commander.$arch\"" "$component/PackageInfo" \
    || { echo "universal.sh: $source names its component otherwise" >&2; exit 1; }
  pkgutil --flatten "$component" "$work/components/$arch.pkg"
done

kbytes() { sed -n 's/.*installKBytes="\([0-9]*\)".*/\1/p' "$work/$1/Distribution" | head -1; }

# hw.optional.arm64 is 1 on Apple silicon, even when the Installer itself runs translated; absent (0) on Intel.
cat > "$work/Distribution" <<EOF
<?xml version="1.0" encoding="utf-8" standalone="yes"?>
<installer-gui-script minSpecVersion="2">
    <domains enable_anywhere="false" enable_currentUserHome="true" enable_localSystem="true"/>
    <title>TekiumCommander</title>
    <options customize="never" require-scripts="false" hostArchitectures="x86_64,arm64"/>
    <script><![CDATA[
function appleSilicon() { return system.sysctl('hw.optional.arm64') == 1; }
]]></script>
    <choices-outline>
        <line choice="arm64"/>
        <line choice="x64"/>
    </choices-outline>
    <choice id="arm64" visible="false" selected="appleSilicon()" enabled="appleSilicon()">
        <pkg-ref id="com.tekium.commander.arm64"/>
    </choice>
    <choice id="x64" visible="false" selected="!appleSilicon()" enabled="!appleSilicon()">
        <pkg-ref id="com.tekium.commander.x64"/>
    </choice>
    <pkg-ref id="com.tekium.commander.arm64" version="$version" onConclusion="none" installKBytes="$(kbytes arm64)">arm64.pkg</pkg-ref>
    <pkg-ref id="com.tekium.commander.x64" version="$version" onConclusion="none" installKBytes="$(kbytes x64)">x64.pkg</pkg-ref>
</installer-gui-script>
EOF
xmllint --noout "$work/Distribution"

out="$packages/TekiumCommander-$version-macos-universal.pkg"
rm -f "$packages"/TekiumCommander-*-macos-universal.pkg
sign=()
[[ -n "$sign_install" ]] && sign=(--sign "$sign_install" --timestamp)
productbuild --distribution "$work/Distribution" --package-path "$work/components" ${sign[@]+"${sign[@]}"} "$out" >/dev/null
if [[ -n "$sign_install" ]]; then
  xcrun notarytool submit "$out" --keychain-profile "$notary" --wait --timeout 30m \
    | tee "$work/notary.log"
  grep -q 'status: Accepted' "$work/notary.log" || { echo "universal.sh: Apple did not accept the pkg" >&2; exit 1; }
  xcrun stapler staple -q "$out"
  spctl --assess --type install "$out" || { echo "universal.sh: Gatekeeper refuses the pkg" >&2; exit 1; }
fi
if pkgutil --payload-files "$out" | grep -E '(^|/)(__MACOSX|\.DS_Store)(/|$)'; then
  echo "universal.sh: the pkg carries macOS metadata" >&2
  exit 1
fi
rm -rf "$work"
echo "universal.sh: $out ($(du -h "$out" | cut -f1 | tr -d ' '))"
