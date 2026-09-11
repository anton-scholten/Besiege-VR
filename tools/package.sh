#!/usr/bin/env bash
#
# Builds everything and lays out what ships:
#
#   BesiegeVR/Helper/linux-x86_64/besiege-vr-helper      bundled in the Workshop folder
#   BesiegeVR/Helper/windows-x64/besiege-vr-helper.exe   (+ openxr_loader.dll)
#   dist/besiege-vr-helper-linux-x86_64.tar.gz            for a GitHub release
#   dist/besiege-vr-helper-windows-x64.zip
#
# The Windows half needs mingw-w64 (see tools/build-helper-windows.sh) and is
# skipped with a warning if it is missing.

set -euo pipefail

REPO_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
HELPER_DIR="$REPO_DIR/BesiegeVR/Helper"
DIST="$REPO_DIR/dist"

"$REPO_DIR/tools/build.sh"
"$REPO_DIR/tools/build-helper.sh"

rm -rf "$HELPER_DIR" "$DIST"
mkdir -p "$HELPER_DIR/linux-x86_64" "$DIST"
cp "$REPO_DIR/helper/build/besiege-vr-helper" "$HELPER_DIR/linux-x86_64/"
tar -C "$HELPER_DIR/linux-x86_64" -czf "$DIST/besiege-vr-helper-linux-x86_64.tar.gz" besiege-vr-helper

if "$REPO_DIR/tools/build-helper-windows.sh"; then
    mkdir -p "$HELPER_DIR/windows-x64"
    cp "$REPO_DIR/helper/build-windows/besiege-vr-helper.exe" "$REPO_DIR/helper/build-windows/openxr_loader.dll" \
       "$HELPER_DIR/windows-x64/"
    (cd "$HELPER_DIR/windows-x64" && zip -q "$DIST/besiege-vr-helper-windows-x64.zip" besiege-vr-helper.exe openxr_loader.dll)
else
    echo "Windows helper not built; the package has the Linux helper only." >&2
fi

# Workshop downloads may not keep the executable bit; say how to run it anyway.
cat > "$HELPER_DIR/README.txt" <<'EOF'
Besiege VR helper -- run this beside Besiege, with your headset's OpenXR runtime
(SteamVR, WiVRn, Monado) already started.

Linux:    sh -c 'chmod +x linux-x86_64/besiege-vr-helper && linux-x86_64/besiege-vr-helper'
Windows:  double-click windows-x64\besiege-vr-helper.exe (keep openxr_loader.dll beside it)

Source, options and troubleshooting: https://github.com/anton-scholten/Besiege-VR
EOF

echo
echo "Packaged:"
find "$HELPER_DIR" "$DIST" -type f | sed "s|$REPO_DIR/||"
