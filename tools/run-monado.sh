#!/usr/bin/env bash
#
# Runs a self-built Monado (with Basalt, for positional tracking of WMR headsets such as
# the HP Reverb G2) in place of the distribution's socket-activated one:
#
#   ./tools/run-monado.sh                 run it in this terminal; Ctrl+C to stop
#   ./tools/run-monado.sh --sim           simulated headset instead (no hardware)
#
# Then start the helper with `--runtime monado`, which prefers this prefix's manifest.
#
# Debian's monado.socket and this cannot both own $XDG_RUNTIME_DIR/monado_comp_ipc, so
# the socket unit is stopped while this runs and started again afterwards.
# PREFIX defaults to ~/.local/share/besiege-vr-xr/prefix; docs/TESTING.md says how to build it.

set -euo pipefail

PREFIX="${PREFIX:-$HOME/.local/share/besiege-vr-xr/prefix}"
SERVICE="$PREFIX/bin/monado-service"
[[ -x "$SERVICE" ]] || { echo "No $SERVICE; build Monado into PREFIX first (docs/TESTING.md)." >&2; exit 1; }

had_socket=0
if systemctl --user is-active --quiet monado.socket 2>/dev/null; then had_socket=1; fi
systemctl --user stop monado.service monado.socket 2>/dev/null || true
restore() {
    if [[ $had_socket == 1 ]]; then systemctl --user start monado.socket || true; fi
}
trap restore EXIT

export LD_LIBRARY_PATH="$PREFIX/lib${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
export VIT_SYSTEM_LIBRARY_PATH="${VIT_SYSTEM_LIBRARY_PATH:-$PREFIX/lib/libbasalt.so}"
export XRT_COMPOSITOR_LOG="${XRT_COMPOSITOR_LOG:-info}"

if [[ "${1:-}" == "--sim" ]]; then
    export SIMULATED_ENABLE=1 XRT_COMPOSITOR_FORCE_XCB=1
fi

# Not exec: the trap must still put the socket unit back when the service exits.
# monado-service polls stdin for console commands and refuses to start when stdin is
# /dev/null (epoll cannot watch it), as it is in the background; give it an idle pipe.
if [[ -t 0 ]]; then
    "$SERVICE"
else
    coproc IDLE { sleep infinity; }
    trap 'kill "$IDLE_PID" 2>/dev/null; restore' EXIT
    "$SERVICE" <&"${IDLE[0]}"
fi
