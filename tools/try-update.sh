#!/usr/bin/env bash
#
# Lets you see the mod's self-update in the game, without touching the game's files.
#
#   tools/try-update.sh          pack the current tree as a release (tools/package.sh), and arm a
#                                trial: the next start of Besiege offers it as "v9.9.9" on the title
#   tools/try-update.sh --clean  disarm the trial and remove the scratch folder
#
# Start Besiege as usual (Steam, run_besiegevr.sh), in the headset or not. On the title screen a
# window offers the update; UPDATE downloads nothing (the archive is local), unpacks it into a scratch
# folder instead of the game folder, and says to restart. WHAT'S NEW opens the releases page. The
# trial is read once (the mod deletes its switch file), so the start after is normal.
#
# The switch is update-trial.txt in the mod's config folder ($XDG_CONFIG_HOME/besiege-vr or
# ~/.config/besiege-vr), lines BESIEGEVR_UPDATE_FILE=<archive> and BESIEGEVR_UPDATE_DIR=<folder>:
# the same names as the environment variables a test game takes (docs/TESTING.md).

set -euo pipefail
REPO_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
CONFIG="${XDG_CONFIG_HOME:-$HOME/.config}/besiege-vr"
SWITCH="$CONFIG/update-trial.txt"
SCRATCH="${XDG_CACHE_HOME:-$HOME/.cache}/besiegevr-update-trial"
ARCHIVE="$REPO_DIR/dist/besiege-vr-update.tar"

if [[ "${1:-}" == "--clean" ]]; then
    rm -f "$SWITCH"
    rm -rf "$SCRATCH"
    echo "Trial disarmed; $SCRATCH removed."
    exit 0
fi

if [[ ! -f "$ARCHIVE" || "${1:-}" == "--repack" ]] || [[ -n "$(find "$REPO_DIR/BesiegeVR" "$REPO_DIR/plugin/src" -newer "$ARCHIVE" -print -quit 2>/dev/null)" ]]; then
    echo "Packing the current tree (tools/package.sh)..."
    "$REPO_DIR/tools/package.sh" >/dev/null
fi
[[ -f "$ARCHIVE" ]] || { echo "No $ARCHIVE after packing." >&2; exit 1; }

rm -rf "$SCRATCH"
mkdir -p "$SCRATCH" "$CONFIG"
printf 'BESIEGEVR_UPDATE_FILE=%s\nBESIEGEVR_UPDATE_DIR=%s\n' "$ARCHIVE" "$SCRATCH" > "$SWITCH"

echo "Armed. Start Besiege as usual: the title screen offers Besiege VR v9.9.9."
echo "UPDATE unpacks into $SCRATCH (the game is left alone)."
echo "Afterwards: ls -R $SCRATCH   to see what it wrote;  tools/try-update.sh --clean  to tidy up."
