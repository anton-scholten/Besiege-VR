#!/usr/bin/env bash
#
# Compiles the mod into BesiegeVR/BesiegeVR.dll, and its loader into
# BesiegeVR/BesiegeVR.Loader.dll, with Besiege's OWN C# compiler (C# 4).
#
#   ./tools/build.sh            build the mod's assembly
#   ./tools/build.sh --check    compile to a temp file only (see verify-build.sh)
#
# No C# toolchain needed: loads the game's libmono.so and calls
# Mono.CSharp.CompilerCallableEntryPoint.InvokeCompiler in its mcs.dll, the code
# path the game uses. gcc is needed once, to build the host.
#
# The helper app (helper/) is built separately by tools/build-helper.sh.
#
# Set BESIEGE_DIR if the install is not auto-detected.

set -euo pipefail

REPO_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SRC_DIR="$REPO_DIR/BesiegeVR/BesiegeVRScripts"
BUILD_DIR="${TMPDIR:-/tmp}/besiege-vr-build"
OUT="$REPO_DIR/BesiegeVR/BesiegeVR.dll"

CHECK_ONLY=0
[[ "${1:-}" == "--check" ]] && CHECK_ONLY=1

# Compile to a scratch file and rename into place: a failed compile cannot leave
# a truncated assembly, and a running game holding the old one does not block it.
mkdir -p "$BUILD_DIR"
TMP_OUT="$BUILD_DIR/BesiegeVR.$$.dll"
trap 'rm -f "$TMP_OUT"' EXIT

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
        [[ -f "$dir/Besiege_Data/Managed/mcs.dll" ]] && { echo "$dir"; return; }
    done
    return 1
}

if ! BESIEGE="$(find_besiege)"; then
    echo "Could not find Besiege. Set BESIEGE_DIR to your install directory." >&2
    exit 1
fi

DATA="$BESIEGE/Besiege_Data"
export LIBMONO="$DATA/Mono/x86_64/libmono.so"
export MANAGED="$DATA/Managed"
export MONOETC="$DATA/Mono/etc"
echo "Besiege: $BESIEGE"

HOST="$BUILD_DIR/besiegecc"
for tool in besiegecc monohost; do
    if [[ ! -x "$BUILD_DIR/$tool" || "$REPO_DIR/tools/$tool.c" -nt "$BUILD_DIR/$tool" ]]; then
        echo "Building $tool host..."
        gcc -O1 -o "$BUILD_DIR/$tool" "$REPO_DIR/tools/$tool.c" -ldl
    fi
done

echo "Compiling $(ls "$SRC_DIR"/*.cs | wc -l) source files with Besiege's compiler..."
set +e
"$HOST" -target:library -out:"$TMP_OUT" \
    -lib:"$MANAGED" \
    -r:UnityEngine.dll -r:UnityEngine.UI.dll -r:UnityEngine.Networking.dll \
    -r:Assembly-CSharp.dll -r:Assembly-CSharp-firstpass.dll \
    -r:System.dll -r:System.Core.dll \
    "$SRC_DIR"/*.cs
rc=$?
set -e

if [[ $rc -ne 0 ]]; then
    cat >&2 <<'EOF'

Build FAILED. The previously built assembly, if any, was left untouched.

CS#### errors are ordinary compile errors. A SIGSEGV inside Mono.CSharp is a
construct this ancient compiler cannot handle -- the known one is any `enum`
declaration; use int constants.
EOF
    exit $rc
fi

# The loader (loader/Loader.cs): started by UnityDoorstop, starts BesiegeVR.dll. Built against
# the game's own Mono.Cecil, which it then uses from Besiege_Data/Managed.
TMP_LOADER="$BUILD_DIR/BesiegeVR.Loader.$$.dll"
trap 'rm -f "$TMP_OUT" "$TMP_LOADER"' EXIT
if ! "$HOST" -target:library -out:"$TMP_LOADER" -lib:"$MANAGED" \
        -r:Mono.Cecil.dll -r:System.dll "$REPO_DIR/loader/Loader.cs"; then
    echo "Loader build FAILED. The previously built assemblies were left untouched." >&2
    exit 1
fi

if [[ $CHECK_ONLY -eq 1 ]]; then
    echo "Build OK (check only; $(stat -c%s "$TMP_OUT") bytes, not installed)"
else
    mv -f "$TMP_OUT" "$OUT"
    mv -f "$TMP_LOADER" "$REPO_DIR/BesiegeVR/BesiegeVR.Loader.dll"
    echo "Build OK -> $OUT, BesiegeVR/BesiegeVR.Loader.dll"
fi
