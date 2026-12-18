#!/usr/bin/env bash
# Builds the plugin for 64-bit Windows with mingw-w64 (Debian: apt install mingw-w64):
# plugin/build-windows/besiegevr.dll, linked against Khronos' openxr_loader.dll
# (plugin/third_party/openxr/windows). The mod and the loader are the same on both systems
# (tools/build.sh).
set -euo pipefail
REPO_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BUILD="$REPO_DIR/plugin/build-windows"
command -v x86_64-w64-mingw32-g++ >/dev/null || { echo "mingw-w64 is not installed (apt install mingw-w64)" >&2; exit 1; }
cmake -S "$REPO_DIR/plugin" -B "$BUILD" -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_TOOLCHAIN_FILE="$REPO_DIR/plugin/cmake/mingw-w64.cmake" \
    -DOPENXR_LOADER_DLL="$REPO_DIR/plugin/third_party/openxr/windows/openxr_loader.dll" >/dev/null
cmake --build "$BUILD" -j"$(nproc)" --target besiegevr
echo "built $BUILD/besiegevr.dll"
