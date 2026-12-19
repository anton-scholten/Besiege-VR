#!/usr/bin/env bash
#
# Installs Besiege VR into the game folder. Not through Besiege's mod loader: UnityDoorstop
# starts our loader before the game (docs/NATIVE-PLAN.md, third_party/doorstop/README.md).
#
#   ./tools/install.sh              build, then link (development: a rebuild is picked up
#                                   by the next game start)
#   ./tools/install.sh --copy       build, then copy instead
#   ./tools/install.sh --uninstall  remove it again
#   ./tools/install.sh --no-build   skip the build steps
#
# Puts into the Besiege folder:
#   BesiegeVR/            BesiegeVR.dll, BesiegeVR.Loader.dll, Rulers/ and Icons/ (a link to the repo's, or a copy)
#   run_besiegevr.sh      doorstop's start script, pointed at the loader
#   libdoorstop.so
#   Besiege_Data/Plugins/x86_64/libbesiegevr.so   the OpenXR side (plugin/, CMake target besiegevr),
#       with libopenxr_loader.so.1 and libjsoncpp.so.26 beside it: Steam's container has no
#       jsoncpp, which the system's OpenXR loader needs
# and removes the old Besiege_Data/Mods/BesiegeVR, from when the mod went through
# Besiege's loader (both would start it).
#
# Steam launch option: `./run_besiegevr.sh %command%` (Steam starts the game in its folder).
# Set BESIEGE_DIR if the install is not auto-detected.

set -euo pipefail

REPO_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SRC="$REPO_DIR/BesiegeVR"
DOORSTOP="$REPO_DIR/third_party/doorstop"

MODE="link"
BUILD=1
for arg in "$@"; do
    case "$arg" in
        --uninstall) MODE="uninstall"; BUILD=0 ;;
        --copy)      MODE="copy" ;;
        --no-build)  BUILD=0 ;;
        *) echo "Unknown option: $arg" >&2; exit 1 ;;
    esac
done

find_besiege() {
    if [[ -n "${BESIEGE_DIR:-}" ]]; then echo "$BESIEGE_DIR"; return; fi
    local candidates=(
        "$HOME/.steam/steam/steamapps/common/Besiege"
        "$HOME/.local/share/Steam/steamapps/common/Besiege"
    )
    local vdf
    for vdf in "$HOME/.steam/steam/steamapps/libraryfolders.vdf" \
               "$HOME/.local/share/Steam/steamapps/libraryfolders.vdf"; do
        [[ -f "$vdf" ]] || continue
        while read -r lib; do candidates+=("$lib/steamapps/common/Besiege"); done \
            < <(grep -oE '"path"[[:space:]]+"[^"]+"' "$vdf" | sed -E 's/.*"([^"]+)"$/\1/')
    done
    local dir
    for dir in "${candidates[@]}"; do
        [[ -d "$dir/Besiege_Data" ]] && { echo "$dir"; return; }
    done
    return 1
}

if ! BESIEGE="$(find_besiege)"; then
    echo "Could not find Besiege. Set BESIEGE_DIR to your install directory." >&2
    exit 1
fi

DEST="$BESIEGE/BesiegeVR"
OLD_MOD="$BESIEGE/Besiege_Data/Mods/BesiegeVR"
PLUGINS="$BESIEGE/Besiege_Data/Plugins/x86_64"
PLUGIN_BUILD="$REPO_DIR/plugin/build"
LIB_DIR="/usr/lib/x86_64-linux-gnu"

remove() {
    local path="$1"
    if [[ -L "$path" ]]; then
        rm "$path"; echo "Removed link $path"
    elif [[ -d "$path" ]]; then
        rm -rf "$path"; echo "Removed $path"
    elif [[ -e "$path" ]]; then
        rm -f "$path"; echo "Removed $path"
    fi
}

# Only what this script puts there; another doorstop user's files are left alone.
remove "$OLD_MOD"
if [[ "$MODE" == "uninstall" ]]; then
    remove "$DEST"
    remove "$BESIEGE/run_besiegevr.sh"
    remove "$PLUGINS/libbesiegevr.so"
    remove "$PLUGINS/libopenxr_loader.so.1"
    remove "$PLUGINS/libjsoncpp.so.26"
    if [[ -f "$BESIEGE/libdoorstop.so" ]] && cmp -s "$BESIEGE/libdoorstop.so" "$DOORSTOP/libdoorstop.so" \
            && [[ ! -e "$BESIEGE/run_bepinex.sh" ]]; then
        remove "$BESIEGE/libdoorstop.so"
    fi
    echo "Besiege VR removed. Take run_besiegevr.sh out of Besiege's Steam launch options."
    exit 0
fi

if [[ $BUILD -eq 1 ]]; then
    BESIEGE_DIR="$BESIEGE" "$REPO_DIR/tools/build.sh"
    cmake -S "$REPO_DIR/plugin" -B "$PLUGIN_BUILD" -DCMAKE_BUILD_TYPE=Release >/dev/null
    cmake --build "$PLUGIN_BUILD" -j"$(nproc)" --target besiegevr
    echo
fi

for f in "$SRC/BesiegeVR.dll" "$SRC/BesiegeVR.Loader.dll" "$PLUGIN_BUILD/libbesiegevr.so" \
         "$LIB_DIR/libopenxr_loader.so.1" "$LIB_DIR/libjsoncpp.so.26"; do
    if [[ ! -f "$f" ]]; then
        echo "$f is missing; build first (without --no-build), or install libopenxr-loader1 / libjsoncpp26." >&2
        exit 1
    fi
done

remove "$DEST"
if [[ "$MODE" == "copy" ]]; then
    mkdir -p "$DEST"
    cp "$SRC/BesiegeVR.dll" "$SRC/BesiegeVR.Loader.dll" "$DEST/"
    cp -r "$SRC/Rulers" "$SRC/Icons" "$DEST/"
    echo "Copied the mod to $DEST"
else
    ln -s "$SRC" "$DEST"
    echo "Linked $DEST -> $SRC"
fi
install -m 755 "$DOORSTOP/run_besiegevr.sh" "$BESIEGE/run_besiegevr.sh"
install -m 755 "$DOORSTOP/libdoorstop.so" "$BESIEGE/libdoorstop.so"
echo "Installed run_besiegevr.sh and libdoorstop.so in $BESIEGE"
mkdir -p "$PLUGINS"
cp "$PLUGIN_BUILD/libbesiegevr.so" "$PLUGINS/"
cp -L "$LIB_DIR/libopenxr_loader.so.1" "$LIB_DIR/libjsoncpp.so.26" "$PLUGINS/"
echo "Installed libbesiegevr.so, libopenxr_loader.so.1, libjsoncpp.so.26 in $PLUGINS"

if pgrep -f 'Besiege\.x86' >/dev/null 2>&1; then
    echo "Besiege is running; restart it to pick this up."
fi

cat <<'EOF'

Done. Next:
  1. Steam launch option for Besiege (Properties -> Launch options):
EOF
echo '       ./run_besiegevr.sh %command%'
cat <<'EOF'
  2. Start Besiege from Steam. It enters VR whenever SteamVR runs.
  3. Console (Ctrl+K): `vr` for status, `vr keys` for the keys.
     Settings and keys: ~/.config/besiege-vr/. Logs there: loader.log, vr.log.
EOF
