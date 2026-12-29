#!/bin/bash
# Builds the Windows package in rewrite/dist/windows/HearthstoneAccess, and the zips to release from it (public since 30
# November 2026: attach them to the Mac release, never as their own "Latest" release, since the Mac apps' updater reads
# the latest release). Run ./build.sh first: this reuses its mod DLL and checks.
#   HearthstoneAccess.dll  the same mod DLL as the Mac (it picks Windows speech and paths at runtime)
#   hsa-patcher.exe        the patcher, self-contained for Windows x64 (no .NET needed)
#   hooks.txt, Strings/, Sounds/, VERSION
# Speech DLLs come from the pinned Tolk release in windows/speech (git-ignored); the installer is
# windows/hsa-windows.ps1. The hooks are only checked against the Mac game's libraries so far: rerun the checks against
# the Windows game's Managed folder (WIN_MANAGED=<folder>) once a copy is here.
set -euo pipefail
cd "$(dirname "$0")"
SRC=dist/HearthstoneAccessRewrite
OUT=dist/windows/HearthstoneAccess
[ -f "$SRC/HearthstoneAccess.dll" ] || { echo "Run ./build.sh first"; exit 1; }
# Speech is required even when building the Windows package on a Mac.
python3 -I windows/prepare-speech.py
speech=(Tolk.dll SAAPI64.dll nvdaControllerClient64.dll)
for dll in "${speech[@]}"; do
    file="windows/speech/$dll"
    if [ ! -f "$file" ] || [ ! -s "$file" ] || [ ! -r "$file" ]; then
        echo "Cannot build the Windows package. $file is missing, empty or unreadable. See rewrite/README.md for the speech libraries." >&2
        exit 1
    fi
done
rm -rf "$OUT" && mkdir -p "$OUT"
dotnet publish Patcher -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true -p:EnableCompressionInSingleFile=true -nologo -v q -o dist/patcher-win-x64
cp "$SRC/HearthstoneAccess.dll" "$SRC/hooks.txt" "$SRC/VERSION" "$OUT/"
cp -R "$SRC/Strings" "$SRC/Sounds" "$OUT/"
cp dist/patcher-win-x64/hsa-patcher.exe "$OUT/"
for dll in "${speech[@]}"; do cp "windows/speech/$dll" "$OUT/$dll"; done
# The message editor's catalog and the built-in Short set (the same as the Mac app's), and the release page for updates
[ -f "$SRC/rewrite-messages.txt" ] || { echo "No rewrite-messages.txt in $SRC: run ./build.sh again"; exit 1; }
python3 app/make-phrases-catalog.py "$SRC/Strings/enUS/ACCESSIBILITY.txt" "$OUT/phrases-catalog.json" "$SRC/rewrite-messages.txt" windows >/dev/null
python3 app/make-short-set.py "$SRC/Strings/enUS/ACCESSIBILITY.txt" "$OUT/short-phrases.txt" >/dev/null
tr -d '[:space:]' < app/update-repo.txt > "$OUT/update-repo.txt"
# The installer and its background helper (windows/hsa-windows.ps1), the double-click launcher and the instructions
cp windows/hsa-windows.ps1 "windows/Install Hearthstone Maccess.cmd" windows/README-Windows.txt "$OUT/"
# Which patcher this is, by its source code (the published program differs from build to build even with the same
# code): the installer reuses the game file it prepared before when the game, the hooks and this are unchanged
cat Patcher/*.cs Patcher/Patcher.csproj | md5 -q > "$OUT/patcher-id.txt"
# The Windows game's own libraries, when there's a copy: the same checks build.sh runs for the Mac
if [ -n "${WIN_MANAGED:-}" ]; then
    REFS="$(mktemp -d)"; cp "$WIN_MANAGED/Assembly-CSharp.dll" "$REFS/"
    dotnet Patcher/bin/Release/net8.0/hsa-patcher.dll refcheck "$OUT/HearthstoneAccess.dll" "$REFS" "$WIN_MANAGED"
    HSA_PLATFORM=windows HSA_MANAGED="$WIN_MANAGED" dotnet Patcher/bin/Release/net8.0/hsa-patcher.dll patch "$REFS/Assembly-CSharp.dll" "$REFS/patched.dll" Mod/hooks.txt
    dotnet Patcher/bin/Release/net8.0/hsa-patcher.dll ilcheck "$REFS/patched.dll" "$REFS/Assembly-CSharp.dll" "$WIN_MANAGED"
    HSA_MANAGED="$WIN_MANAGED" dotnet Patcher/bin/Release/net8.0/hsa-patcher.dll has "$REFS/Assembly-CSharp.dll" $(grep -v '^#' Mod/game-names.txt)
    rm -rf "$REFS"
fi
# Same public-build rules as the Mac package
# (no "| grep -q" in these checks: under pipefail its early exit can turn a match into a pass)
if grep -rqa -- "$HOME" "$OUT"; then echo "The home folder path is in the package:"; grep -rl -a "$HOME" "$OUT"; exit 1; fi
# The app (windows/App, .NET Framework 4.8): "Hearthstone Maccess.exe", the Windows version of the Mac app
VERSION="$(cat "$OUT/VERSION")"
dotnet build windows/App -c Release -nologo -v q -p:Version="$VERSION"
# The background helper's program for a mod that Glacier installs without administrator rights (hsa-windows.ps1, THE
# PLAYER'S HELPER)
dotnet build windows/Helper -c Release -nologo -v q -p:Version="$VERSION"
cp "windows/Helper/bin/Release/net48/Hearthstone Maccess Helper.exe" "$OUT/"
APP="windows/App/bin/Release/net48/Hearthstone Maccess.exe"
# The zip to copy to the PC or attach to the release: the app, the read me and what's new in each version (the same
# changelog as in the Mac's), everything else in files\
NAME="Hearthstone Maccess for Windows"
LEGACY="Hearthstone Access for Windows"
PKG="dist/windows/package/$NAME"
rm -rf dist/windows/package "dist/windows/$NAME.zip" "dist/windows/$LEGACY.zip" && mkdir -p "$PKG"
cp "$APP" "$APP.config" "$PKG/"
cp windows/README-Windows.txt "$PKG/README.txt"
python3 -I tools/make-docs.py "$PKG"
python3 app/public-changelog.py ../changelog.md "Hearthstone Maccess $VERSION" "$PKG/changelog.txt"
cp -R "$OUT" "$PKG/files"
rm -f "$PKG/files/README-Windows.txt"
(cd dist/windows/package && zip -9qr "$NAME.zip" "$NAME")
# The same under the mod's old name, for the updater of versions up to Rewrite 0.4.1: it starts "Hearthstone Access.exe",
# so the app is in this one a second time, under that name
cp "$APP" "$PKG/Hearthstone Access.exe"
cp "$APP.config" "$PKG/Hearthstone Access.exe.config"
(cd dist/windows/package && zip -9qr "$LEGACY.zip" "$NAME")
# Only put the ZIPs where the release script expects them after checking both.
for archive in "$NAME.zip" "$LEGACY.zip"; do
    for dll in "${speech[@]}"; do
        if ! unzip -p "dist/windows/package/$archive" "$NAME/files/$dll" | cmp -s - "windows/speech/$dll"; then
            echo "Cannot verify $dll in $archive. Windows packaging failed." >&2
            exit 1
        fi
    done
done
mv "dist/windows/package/$NAME.zip" "dist/windows/package/$LEGACY.zip" dist/windows/
echo "Windows package: $OUT ($VERSION), zip: dist/windows/$NAME.zip"
