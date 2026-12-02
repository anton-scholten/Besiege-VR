#!/usr/bin/env bash
#
# Builds the helper app into helper/build/besiege-vr-helper.
#
# Needs (Debian/Ubuntu): cmake g++ pkg-config libopenxr-dev libx11-dev libxext-dev libgl-dev
# To test without a headset: monado-service (see docs/TESTING.md), or --no-xr.

set -euo pipefail
REPO_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

cmake -S "$REPO_DIR/helper" -B "$REPO_DIR/helper/build" -DCMAKE_BUILD_TYPE=Release >/dev/null
cmake --build "$REPO_DIR/helper/build" -j"$(nproc)"
HELPER="$REPO_DIR/helper/build/besiege-vr-helper"
echo "Built $HELPER"
echo
echo "Steam launch option for Besiege (Properties -> Launch options), to start it with the game:"
printf '  %q %%command%%\n' "$HELPER"
