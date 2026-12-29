#!/bin/bash
# Exercise the packaging preflight without a game, .NET SDK or real speech DLLs.
set -euo pipefail
scratch="$(mktemp -d "${TMPDIR:-/tmp}/maccess-speech.XXXXXX")"
trap 'rm -rf "$scratch"' EXIT
cp "$(dirname "$0")/../build-windows.sh" "$scratch/"
# Test the release check separately from signing and disk image creation.
sed -n '/^copy_windows_release() {$/,/^}$/p' "$(dirname "$0")/../app/make-app.sh" > "$scratch/check.sh"
cd "$scratch"
mkdir -p dist/HearthstoneAccessRewrite
touch dist/HearthstoneAccessRewrite/HearthstoneAccess.dll
printf '#!/bin/bash\ntouch build-started\nexit 99\n' > dotnet
# Leave the fixture files as supplied so these cases exercise the packaging checks.
printf '#!/bin/bash\n[ "$*" = "-I windows/prepare-speech.py" ]\n' > python3
chmod +x dotnet python3
export PATH="$scratch:$PATH"

reject() {
    if /bin/bash build-windows.sh > build.log 2>&1 || [ -e build-started ] ||
       [ -e dist/windows ] || ! grep -Fq "windows/speech/$1" build.log; then
        cat build.log
        echo "Expected the build to stop before packaging with a diagnostic for $1." >&2
        exit 1
    fi
}

reject Tolk.dll
mkdir -p windows/speech
files=(Tolk.dll SAAPI64.dll nvdaControllerClient64.dll)
for dll in "${files[@]}"; do echo sample > "windows/speech/$dll"; done
for dll in "${files[@]}"; do
    mv "windows/speech/$dll" saved
    reject "$dll"
    touch "windows/speech/$dll"
    reject "$dll"
    mv saved "windows/speech/$dll"
done
echo "Windows speech preflight passed for missing folder, missing files and empty files."

. ./check.sh
REWRITE="$PWD"
PACKAGE="$PWD/dist/HearthstoneAccessRewrite"
VERSION=37.2
name="Hearthstone Maccess for Windows"
current="dist/windows/$name.zip"
legacy="dist/windows/Hearthstone Access for Windows.zip"
mkdir -p dist/windows staged "$name/files"
echo mod > "$PACKAGE/HearthstoneAccess.dll"
cp "$PACKAGE/HearthstoneAccess.dll" windows/speech/*.dll "$name/files/"
echo "$VERSION" > "$name/files/VERSION"
zip -qr valid.zip "$name"
copy_windows_release staged
test -z "$(ls staged)"
for archive in "$current" "$legacy"; do
    for defect in missing empty stale broken; do
        cp valid.zip "$current"
        cp valid.zip "$legacy"
        case "$defect" in
            missing) zip -qd "$archive" "$name/files/Tolk.dll" ;;
            empty) touch empty; cp empty "$name/files/SAAPI64.dll"; zip -q "$archive" "$name/files/SAAPI64.dll" ;;
            stale) echo stale > "$name/files/HearthstoneAccess.dll"; zip -q "$archive" "$name/files/HearthstoneAccess.dll" ;;
            broken) echo damaged > "$archive" ;;
        esac
        if copy_windows_release staged > check.log 2>&1 || [ -n "$(ls staged)" ]; then
            echo "Expected refusal for $defect in $archive." >&2
            exit 1
        fi
    done
done
cp valid.zip "$current"
cp valid.zip "$legacy"
copy_windows_release staged
cmp valid.zip staged/Hearthstone-Maccess-for-Windows.zip
cmp valid.zip staged/Hearthstone-Access-for-Windows.zip
echo "Windows release checks passed for both ZIP names."
