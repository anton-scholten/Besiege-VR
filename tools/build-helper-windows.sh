#!/usr/bin/env bash
#
# Cross-builds the helper for Windows with mingw-w64:
#   helper/build-windows/besiege-vr-helper.exe, with openxr_loader.dll beside it.
#
# Needs g++-mingw-w64-x86-64-posix, or MINGW_PREFIX pointing at an unpacked copy
# of it (`apt-get download` the packages, `dpkg -x` each into one folder -- no
# root needed). Khronos' prebuilt Windows loader is downloaded once into
# helper/third_party/; OPENXR_VERSION picks the release.

set -euo pipefail

REPO_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SRC="$REPO_DIR/helper/src"
OUT="$REPO_DIR/helper/build-windows"
THIRD="$REPO_DIR/helper/third_party"
OPENXR_VERSION="${OPENXR_VERSION:-1.1.63}"

EXTRA=()
if [[ -n "${MINGW_PREFIX:-}" ]]; then
    CXX="$MINGW_PREFIX/usr/bin/x86_64-w64-mingw32-g++-posix"
    GCC_DIR="$(ls -d "$MINGW_PREFIX"/usr/lib/gcc/x86_64-w64-mingw32/*/ | head -1)"
    EXTRA=(-B"$GCC_DIR" -B"$MINGW_PREFIX/usr/bin/x86_64-w64-mingw32-"
           -I"$MINGW_PREFIX/usr/x86_64-w64-mingw32/include"
           -L"$MINGW_PREFIX/usr/x86_64-w64-mingw32/lib" -L"$GCC_DIR")
else
    CXX="$(command -v x86_64-w64-mingw32-g++-posix || true)"
fi
if [[ -z "$CXX" || ! -x "$CXX" ]]; then
    echo "Install g++-mingw-w64-x86-64-posix, or set MINGW_PREFIX to an unpacked copy." >&2
    exit 1
fi

LOADER="$THIRD/openxr_loader_windows-$OPENXR_VERSION"
if [[ ! -d "$LOADER" ]]; then
    mkdir -p "$LOADER"
    zip="$THIRD/openxr_loader_windows-$OPENXR_VERSION.zip"
    echo "Downloading the OpenXR loader $OPENXR_VERSION..."
    curl -fsSL -o "$zip" \
        "https://github.com/KhronosGroup/OpenXR-SDK-Source/releases/download/release-$OPENXR_VERSION/openxr_loader_windows-$OPENXR_VERSION.zip"
    unzip -q "$zip" -d "$LOADER"
    rm -f "$zip"
fi
DLL="$(find "$LOADER" -ipath '*x64*' -name openxr_loader.dll | head -1)"
HEADER="$(find "$LOADER" -name openxr.h | head -1)"
if [[ -z "$DLL" || -z "$HEADER" ]]; then
    echo "The loader archive in $LOADER has no x64 openxr_loader.dll or headers." >&2
    exit 1
fi
INCLUDE="$(dirname "$(dirname "$HEADER")")"

mkdir -p "$OUT"
# The loader is linked by naming its DLL directly; everything else is static, so
# the .exe needs nothing beside it but the loader.
"$CXX" "${EXTRA[@]}" -std=c++17 -O2 -Wall -Wno-missing-field-initializers \
    -I"$INCLUDE" -I"$SRC" \
    "$SRC/main.cpp" "$SRC/launch.cpp" "$SRC/http_server.cpp" "$SRC/stamp.cpp" "$SRC/xr_core.cpp" \
    "$SRC/controllers.cpp" "$SRC/render_models.cpp" "$SRC/backend_d3d11_win.cpp" "$SRC/input_win.cpp" \
    "$DLL" -ld3d11 -ldxgi -lws2_32 -lshell32 -static \
    -o "$OUT/besiege-vr-helper.exe"
cp "$DLL" "$OUT/"
echo "Built $OUT/besiege-vr-helper.exe"
