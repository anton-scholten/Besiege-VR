#!/usr/bin/env bash
#
# Builds everything and packs a release for players: dist/besiege-vr-linux-x86_64.tar.gz,
# laid out as the Besiege folder, so it is extracted straight into it, and
# dist/besiege-vr-update.tar, the same uncompressed, which the mod's updater downloads.
#
#   BesiegeVR/BesiegeVR.dll, BesiegeVR.Loader.dll
#   run_besiegevr.sh, libdoorstop.so
#   Besiege_Data/Plugins/x86_64/libbesiegevr.so, libopenxr_loader.so.1, libjsoncpp.so.26
#   BesiegeVR-README.txt
#
# Set BESIEGE_DIR if the install is not auto-detected (the mod is compiled with the game's
# own compiler).

set -euo pipefail
REPO_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DIST="$REPO_DIR/dist"
STAGE="$DIST/besiege-vr-linux-x86_64"
PLUGIN_BUILD="$REPO_DIR/plugin/build"
LIB_DIR="/usr/lib/x86_64-linux-gnu"

"$REPO_DIR/tools/build.sh"
cmake -S "$REPO_DIR/plugin" -B "$PLUGIN_BUILD" -DCMAKE_BUILD_TYPE=Release >/dev/null
cmake --build "$PLUGIN_BUILD" -j"$(nproc)" --target besiegevr

rm -rf "$STAGE"
mkdir -p "$STAGE/BesiegeVR" "$STAGE/Besiege_Data/Plugins/x86_64"
cp "$REPO_DIR/BesiegeVR/BesiegeVR.dll" "$REPO_DIR/BesiegeVR/BesiegeVR.Loader.dll" "$STAGE/BesiegeVR/"
cp -r "$REPO_DIR/BesiegeVR/Rulers" "$REPO_DIR/BesiegeVR/Icons" "$STAGE/BesiegeVR/"
install -m 755 "$REPO_DIR/third_party/doorstop/run_besiegevr.sh" "$REPO_DIR/third_party/doorstop/libdoorstop.so" "$STAGE/"
cp "$PLUGIN_BUILD/libbesiegevr.so" "$STAGE/Besiege_Data/Plugins/x86_64/"
cp -L "$LIB_DIR/libopenxr_loader.so.1" "$LIB_DIR/libjsoncpp.so.26" "$STAGE/Besiege_Data/Plugins/x86_64/"

cat > "$STAGE/BesiegeVR-README.txt" <<'TXT'
Besiege VR (Linux, SteamVR)

1. Extract this archive into the Besiege folder
   (Steam: right-click Besiege > Manage > Browse local files).
2. Steam: right-click Besiege > Properties > Launch options:
       "<the Besiege folder>/run_besiegevr.sh" %command%
3. Start Besiege from Steam. It enters VR whenever SteamVR runs and plays flat otherwise.

Console (Ctrl+K): `vr` for status, `vr keys` for the keys, `vr report` writes report.txt
with every log, to attach to an issue when something goes wrong.
Settings, keys and logs: ~/.config/besiege-vr/.
To remove: clear the launch option, delete BesiegeVR/, run_besiegevr.sh, libdoorstop.so
and the three .so files in Besiege_Data/Plugins/x86_64/.

Source and troubleshooting: https://github.com/anton-scholten/Besiege-VR
TXT

tar -C "$STAGE" -czf "$DIST/besiege-vr-linux-x86_64.tar.gz" .
# The same files uncompressed, for the mod's updater (the game's Mono has no zlib). Attach both
# to a GitHub release tagged vX.Y.Z above VrVersion.Current (BesiegeVR/BesiegeVRScripts/VrUpdate.cs).
tar -C "$STAGE" --format=ustar -cf "$DIST/besiege-vr-update.tar" .
echo "Packaged $DIST/besiege-vr-linux-x86_64.tar.gz:"
tar -tzf "$DIST/besiege-vr-linux-x86_64.tar.gz"
