#!/usr/bin/env bash
#
# Installs the mod into Besiege's Mods folder.
#
#   ./tools/install.sh              build, then symlink the mod (development: a
#                                   rebuild is picked up by the next game start)
#   ./tools/install.sh --copy       build, then copy instead
#   ./tools/install.sh --uninstall  remove it again
#   ./tools/install.sh --no-build   skip the build step
#
# Besiege reads mods once at startup, so restart the game afterwards.
# The helper app is separate: tools/build-helper.sh.
# Set BESIEGE_DIR if the install is not auto-detected.

set -euo pipefail

REPO_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
MOD_NAME="BesiegeVR"
SRC="$REPO_DIR/$MOD_NAME"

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

MODS="$BESIEGE/Besiege_Data/Mods"
DEST="$MODS/$MOD_NAME"

if [[ "$MODE" == "uninstall" ]]; then
    if [[ -L "$DEST" ]]; then
        rm "$DEST"; echo "Removed symlink $DEST"
    elif [[ -d "$DEST" ]]; then
        rm -rf "$DEST"; echo "Removed $DEST"
    else
        echo "Nothing installed at $DEST"
    fi
    exit 0
fi

if [[ $BUILD -eq 1 ]]; then
    BESIEGE_DIR="$BESIEGE" "$REPO_DIR/tools/build.sh"
    echo
fi

if [[ ! -f "$SRC/BesiegeVR.dll" ]]; then
    echo "$MOD_NAME/BesiegeVR.dll is missing; run ./tools/build.sh first." >&2
    exit 1
fi

# A malformed Mod.xml gives no error in game: the mod just never appears.
if command -v python3 >/dev/null 2>&1; then
    if ! python3 - "$SRC" <<'PY'
import os, sys, xml.dom.minidom
src = sys.argv[1]
try:
    root = xml.dom.minidom.parse(os.path.join(src, "Mod.xml")).documentElement
except Exception as e:
    sys.exit("Mod.xml is not valid XML: %s" % e)
for tag in ("Name", "Author", "Version", "Description", "MultiplayerCompatible"):
    if not root.getElementsByTagName(tag):
        sys.exit("Mod.xml lacks required <%s>" % tag)
missing = [n.getAttribute("path") for n in root.getElementsByTagName("Assembly")
           if not os.path.exists(os.path.join(src, n.getAttribute("path")))]
if missing:
    sys.exit("Mod.xml names files that are not there: %s" % ", ".join(missing))
PY
    then
        echo "Refusing to install: the manifest is broken (see above)." >&2
        exit 1
    fi
fi

mkdir -p "$MODS"
[[ -L "$DEST" ]] && rm "$DEST"
[[ -d "$DEST" ]] && rm -rf "$DEST"

if [[ "$MODE" == "copy" ]]; then
    cp -r "$SRC" "$DEST"
    rm -rf "$DEST/BesiegeVRScripts"
    echo "Copied mod to $DEST"
else
    ln -s "$SRC" "$DEST"
    echo "Linked $DEST -> $SRC"
fi

if pgrep -f 'Besiege\.x86' >/dev/null 2>&1; then
    echo "Besiege is running; restart it to pick this up."
fi

cat <<'EOF'

Done. Next:
  1. Start the helper (tools/build-helper.sh builds it), then Besiege.
  2. Enable "Besiege VR" in the mods menu and enter a level.
  3. Console (Ctrl+K): `vr` for status, `vr dump` to list cameras and canvases.

The game writes the generated mod ID into Mod.xml on first load. With a symlink
that lands in the working copy -- commit it, it must never change.
EOF
