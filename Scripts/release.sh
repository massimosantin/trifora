#!/bin/bash
# Builds the packages of a version of Trifora with Velopack's vpk, into
# releases/ (kept out of git): for each system and processor, the package the
# updates download (.nupkg), its line in releases.<rid>.json, an installer
# and a portable copy. Nothing is uploaded.
#
#   Scripts/release.sh 0.2.0                          # all six below
#   Scripts/release.sh 0.2.0 osx-arm64 linux-x64      # only these
#   RELEASE_NOTES=notes.md Scripts/release.sh 0.2.0   # what is new, in Markdown
#
# Runtimes: osx-arm64 osx-x64 win-arm64 win-x64 linux-arm64 linux-x64. The
# macOS packages are made only on a Mac; vpk makes those of Windows and Linux
# on any system, but signs Windows' only on Windows.
#
# Signing, when there are certificates (none yet: see docs/DEVELOPMENT.md):
#   TRIFORA_MAC_SIGN_APP_IDENTITY      "Developer ID Application: …"
#   TRIFORA_MAC_SIGN_INSTALL_IDENTITY  "Developer ID Installer: …"
#   TRIFORA_MAC_NOTARY_PROFILE         a profile saved with `xcrun notarytool store-credentials`
#   TRIFORA_WINDOWS_SIGN_PARAMS        the arguments of signtool, run on Windows
set -euo pipefail
cd "$(dirname "$0")/.."

version="${1:-}"
if [[ ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
    echo "Usage: Scripts/release.sh <version, as 1.2.3> [runtime…]" >&2
    exit 2
fi
shift
runtimes=("$@")
[ ${#runtimes[@]} -eq 0 ] && runtimes=(osx-arm64 osx-x64 win-arm64 win-x64 linux-arm64 linux-x64)

repository=https://github.com/massimosantin/trifora
out="${TRIFORA_RELEASES_DIR:-releases}"
work="artifacts/release-$version"
mkdir -p "$out"

# A version is built once: its packages may already be out there.
for rid in "${runtimes[@]}"; do
    if [ -e "$out/Trifora-$version-$rid-full.nupkg" ] || grep -qs "\"Version\":\"$version\"" "$out/releases.$rid.json"; then
        echo "Trifora $version for $rid is already in $out/: choose a higher version." >&2
        exit 1
    fi
done

notes="${RELEASE_NOTES:-}"
if [ -z "$notes" ]; then
    notes="$work/notes.md"
    mkdir -p "$work"
    printf 'Trifora %s: what is new is on [its release page](%s/releases/tag/v%s).\n' "$version" "$repository" "$version" > "$notes"
fi

dotnet tool restore >/dev/null
built=()

for rid in "${runtimes[@]}"; do
    case "$rid" in
        osx-*)
            if [ "$(uname)" != Darwin ]; then
                echo "==> $rid: skipped, macOS packages are made on a Mac." >&2
                continue
            fi
            directive="" exe=Trifora icon=Packaging/AppIcon.icns ;;
        win-*)
            directive="" exe=Trifora.exe icon=Packaging/AppIcon.ico
            # vpk packs for Windows on a Mac or Linux too, without signing.
            if [ "$(uname)" = Darwin ] || [ "$(uname)" = Linux ]; then directive="[win]"; fi ;;
        linux-*)
            # An AppImage is a squashfs: vpk needs mksquashfs (Linux: squashfs-tools; Mac: brew install squashfs).
            if ! command -v mksquashfs >/dev/null; then
                echo "==> $rid: skipped, mksquashfs is not installed." >&2
                continue
            fi
            directive="" exe=Trifora icon=Packaging/AppIcon.png
            if [ "$(uname)" != Linux ]; then directive="[linux]"; fi ;;
        *) echo "Unknown runtime: $rid" >&2; exit 2 ;;
    esac

    echo "==> $rid"
    publish="$work/$rid"
    rm -rf "$publish"
    dotnet publish src/Trifora.App/Trifora.App.csproj \
        --configuration Release --runtime "$rid" --self-contained \
        -p:Version="$version" -p:PublishAot=false \
        --output "$publish" --nologo --verbosity quiet

    extra=()
    case "$rid" in
        osx-*)
            plist="$work/Info-$rid.plist"
            sed "s/@VERSION@/$version/g" Packaging/Info.plist > "$plist"
            # The bundle id, com.massimosantin.trifora, is in the plist.
            extra+=(--plist "$plist")
            # Signing and notarization: without these the app is unsigned, and
            # macOS asks before opening it the first time.
            [ -n "${TRIFORA_MAC_SIGN_APP_IDENTITY:-}" ] && extra+=(--signAppIdentity "$TRIFORA_MAC_SIGN_APP_IDENTITY")
            [ -n "${TRIFORA_MAC_SIGN_INSTALL_IDENTITY:-}" ] && extra+=(--signInstallIdentity "$TRIFORA_MAC_SIGN_INSTALL_IDENTITY")
            [ -n "${TRIFORA_MAC_NOTARY_PROFILE:-}" ] && extra+=(--notaryProfile "$TRIFORA_MAC_NOTARY_PROFILE")
            ;;
        win-*)
            # Without signing, SmartScreen warns before the installer runs.
            [ -n "${TRIFORA_WINDOWS_SIGN_PARAMS:-}" ] && extra+=(--signParams "$TRIFORA_WINDOWS_SIGN_PARAMS")
            ;;
    esac

    # shellcheck disable=SC2086 # the directive is empty on the Mac's own packages
    dotnet vpk $directive pack --skip-updates \
        --packId Trifora --packVersion "$version" --packDir "$publish" --mainExe "$exe" \
        --packTitle Trifora --packAuthors "Massimo A. Santin" --icon "$icon" \
        --channel "$rid" --runtime "$rid" --releaseNotes "$notes" --outputDir "$out" \
        ${extra[@]+"${extra[@]}"}
    built+=("$rid")
done

if [ ${#built[@]} -eq 0 ]; then
    echo "Nothing built." >&2
    exit 1
fi

echo
echo "Ready in $out/. Nothing has been uploaded. To publish, once the feed is decided (docs/DECISIONS.md, \"Updates\"):"
echo "  for rid in ${built[*]}; do"
echo "    dotnet vpk upload github --repoUrl $repository --token <token> --tag v$version --releaseName \"Trifora $version\" --channel \$rid --outputDir $out --merge"
echo "  done"
echo "  then publish the draft release v$version on GitHub."
