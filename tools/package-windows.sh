#!/usr/bin/env bash
# A Windows release: dist/besiege-vr-windows-x64.zip, laid out as the Besiege folder, and
# dist/besiege-vr-update-windows.tar, the same files for the in-game updater (VrUpdate).
set -euo pipefail
REPO_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DIST="$REPO_DIR/dist"
STAGE="$DIST/besiege-vr-windows-x64"

"$REPO_DIR/tools/build.sh"
"$REPO_DIR/tools/build-windows.sh"

rm -rf "$STAGE"
mkdir -p "$STAGE/BesiegeVR" "$STAGE/Besiege_Data/Plugins"
cp "$REPO_DIR/BesiegeVR/BesiegeVR.dll" "$REPO_DIR/BesiegeVR/BesiegeVR.Loader.dll" "$STAGE/BesiegeVR/"
cp -r "$REPO_DIR/BesiegeVR/Rulers" "$REPO_DIR/BesiegeVR/Icons" "$STAGE/BesiegeVR/"
# Doorstop: Windows loads winhttp.dll from the game's folder first, and doorstop's proxy starts
# our loader (doorstop_config.ini) before the game's own code. No launch script.
cp "$REPO_DIR/third_party/doorstop/windows/winhttp.dll" "$REPO_DIR/third_party/doorstop/windows/doorstop_config.ini" "$STAGE/"
# Unity finds the plugin in Besiege_Data/Plugins; Windows finds the plugin's own dependency
# (openxr_loader.dll) beside the game's executable, which is always searched.
cp "$REPO_DIR/plugin/build-windows/besiegevr.dll" "$STAGE/Besiege_Data/Plugins/"
cp "$REPO_DIR/plugin/third_party/openxr/windows/openxr_loader.dll" "$STAGE/"

cat > "$STAGE/BesiegeVR-README.txt" <<'TXT'
Besiege VR (Windows, SteamVR)

1. Extract this archive into the Besiege folder
   (Steam: right-click Besiege > Manage > Browse local files).
2. Steam: right-click Besiege > Properties > Launch options:
       -force-glcore
   Besiege VR takes the picture from the game's OpenGL; without this Besiege draws with
   Direct3D and stays flat (BesiegeVR's log says so).
3. In SteamVR: Settings > OpenXR > "Set SteamVR as OpenXR runtime".
4. Start Besiege from Steam. It enters VR whenever SteamVR runs and plays flat otherwise.

Console (Ctrl+K): `vr` for status, `vr keys` for the keys, `vr report` writes report.txt
with every log, to attach to an issue when something goes wrong.
Settings, keys and logs: %APPDATA%\besiege-vr\.
To remove: clear the launch option, delete BesiegeVR\, winhttp.dll, doorstop_config.ini,
openxr_loader.dll and Besiege_Data\Plugins\besiegevr.dll.

Source and troubleshooting: https://github.com/anton-scholten/Besiege-VR
TXT
sed -i 's/$/\r/' "$STAGE/BesiegeVR-README.txt" "$STAGE/doorstop_config.ini"

rm -f "$DIST/besiege-vr-windows-x64.zip"
(cd "$STAGE" && zip -qr "$DIST/besiege-vr-windows-x64.zip" .)
tar -C "$STAGE" --format=ustar -cf "$DIST/besiege-vr-update-windows.tar" .
echo "Packaged $DIST/besiege-vr-windows-x64.zip:"
unzip -l "$DIST/besiege-vr-windows-x64.zip" | sed -n '4,$p'
