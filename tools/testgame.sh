#!/usr/bin/env bash
#
# A test game kept running, driven by commands (docs/TESTING.md, "A test game kept running").
#
#   tools/testgame.sh start [editor|title|scene <name>] [-- <game args>]
#   tools/testgame.sh cmd '<command>' [timeout]   # click, hover, where, call, panes, eye, tree, scene, vr, set, wait
#   tools/testgame.sh wait '<regex>' [timeout]    # a Player.log line of this run
#   tools/testgame.sh shot [name] [both|full]     # the headset's left eye, halved, to $OUT/<name>.png
#   tools/testgame.sh xclick <x> <y> [c|up|down] # X pointer to that game pixel (2560x1440); c clicks, up/down: 3 wheel steps
#   tools/testgame.sh move                        # put the game and Monado windows side by side again
#   tools/testgame.sh log [lines]                 # the mod's last lines
#   tools/testgame.sh stop                        # quit the game, put config back, stop Monado
#
# Do not wrap it in flock: start takes /tmp/besiegevr-game.lock itself and the game keeps it.
# Environment for the game is taken from the caller (BESIEGEVR_TEST_HANDS=20 tools/testgame.sh start).
# By default the run skips Workshop mods (BESIEGEVR_TEST_NOWORKSHOP=1; WORKSHOP=1 keeps them),
# runs windowed at 1920x1080 on Monado's simulated headset (QWERTY=1: keyboard and mouse), and starts in the level editor.
# The player's settings.txt, panes.txt and Unity prefs are copied aside at start and put back at stop.
# Files the game dumps (pane-*.png, eye-*.png) are moved to $OUT after each command.
set -uo pipefail

STATE="${BESIEGEVR_TEST_DIR:-$HOME/.cache/besiegevr-test}/session"
OUT="${BESIEGEVR_TEST_OUT:-$HOME/.cache/besiegevr-test/out}"
CONFIG="${XDG_CONFIG_HOME:-$HOME/.config}/besiege-vr"
PREFS="$HOME/.config/unity3d/Spiderling Games/Besiege/prefs"
LOG="$HOME/.config/unity3d/Spiderling Games/Besiege/Player.log"
MONADO_JSON="${MONADO_JSON:-/usr/share/openxr/1/openxr_monado.json}"
LOCK=/tmp/besiegevr-game.lock
mkdir -p "$STATE" "$OUT"

find_besiege() {
    if [[ -n "${BESIEGE_DIR:-}" ]]; then echo "$BESIEGE_DIR"; return; fi
    local vdf lib
    for vdf in "$HOME/.steam/steam/steamapps/libraryfolders.vdf" "$HOME/.local/share/Steam/steamapps/libraryfolders.vdf"; do
        [[ -f "$vdf" ]] || continue
        while read -r lib; do
            [[ -x "$lib/steamapps/common/Besiege/Besiege.x86_64" ]] && { echo "$lib/steamapps/common/Besiege"; return; }
        done < <(grep -oE '"path"[[:space:]]+"[^"]+"' "$vdf" | sed -E 's/.*"([^"]+)"$/\1/')
    done
    return 1
}

# Test games only: their environment names a runtime. Never pkill -f.
test_pids() {
    local p
    for p in $(pidof Besiege.x86_64); do grep -qz BESIEGEVR_RUNTIME "/proc/$p/environ" 2>/dev/null && echo "$p"; done
}

# Waits for a line matching $1 in this run's Player.log, at most $2 seconds; prints it.
wait_log() {
    local re="$1" timeout="${2:-120}" end=$((SECONDS + ${2:-120})) grace=$((SECONDS + ${GRACE:-0})) line
    while (( SECONDS < end )); do
        line=$(grep -aE -m1 -- "$re" "$LOG" 2>/dev/null) && { echo "$line"; return 0; }
        (( SECONDS < grace )) || [[ -n "$(test_pids)" ]] || { echo "game is not running" >&2; return 2; }
        sleep 0.25
    done
    echo "timed out after ${timeout}s waiting for: $re" >&2
    return 1
}

move_windows() {
    command -v qdbus6 >/dev/null || return 0
    local js="$STATE/move.js" id
    cat > "$js" <<'EOF'
// By fractions of the screen, which `shot` crops by: the desktop may be scaled.
var sw = workspace.virtualScreenSize.width, sh = workspace.virtualScreenSize.height;
var ws = workspace.windowList();
for (var i = 0; i < ws.length; i++) {
    var w = ws[i];
    // Monado's debug window (QWERTY=1) takes the qwerty driver's keys and mouse: under the game, focused.
    if (w.caption.indexOf("Monado!") == 0) { w.frameGeometry = {x: 0, y: sh * 0.45, width: sw * 0.42, height: sh * 0.5}; workspace.activeWindow = w; }
    else if (w.caption.indexOf("Monado") >= 0) { w.keepAbove = true; w.frameGeometry = {x: sw * 0.42, y: 0, width: sw * 0.58, height: sh * 0.62}; }
    else if (w.caption == "Besiege") { w.fullScreen = false; w.frameGeometry = {x: 0, y: 0, width: sw * 0.42, height: sh * 0.42}; }
}
EOF
    id=$(qdbus6 org.kde.KWin /Scripting org.kde.kwin.Scripting.loadScript "$js" bvrmove$$ 2>/dev/null)
    qdbus6 org.kde.KWin "/Scripting/Script$id" org.kde.kwin.Script.run >/dev/null 2>&1 \
        || qdbus6 org.kde.KWin /Scripting org.kde.kwin.Scripting.start >/dev/null 2>&1
    sleep 0.5
    qdbus6 org.kde.KWin /Scripting org.kde.kwin.Scripting.unloadScript bvrmove$$ >/dev/null 2>&1
}

collect() {
    local f
    for f in "$CONFIG"/pane-*.png "$CONFIG"/eye-*.png; do
        [[ -e "$f" ]] && mv -f "$f" "$OUT/" && echo "$OUT/$(basename "$f")"
    done
}

start() {
    # The game holds the lock (fd 9, inherited) as long as it runs: one test game per machine,
    # and other sessions' `flock /tmp/besiegevr-game.lock <install or test>` wait for it.
    exec 9>"$LOCK"
    flock -w 15 9 || { echo "$LOCK is held: another test or install is running" >&2; return 1; }
    [[ -z "$(pidof Besiege.x86_64)" ]] || { echo "Besiege is already running: not starting a test game" >&2; return 1; }
    local where="editor" scene="" args=()
    case "${1:-}" in
        editor|title) where="$1"; shift ;;
        scene) where="scene"; scene="$2"; shift 2 ;;
    esac
    [[ "${1:-}" == "--" ]] && shift
    args=("$@")
    case "$where" in
        editor) args=(+dedicated 3 +leveleditor_only "${args[@]}") ;;
        scene) args=(+load_scene "$scene" "${args[@]}") ;;
    esac
    local game; game="$(find_besiege)" || { echo "Besiege not found: set BESIEGE_DIR" >&2; return 1; }

    for f in settings.txt panes.txt; do [[ -f "$CONFIG/$f" ]] && cp -f "$CONFIG/$f" "$STATE/$f.bak"; done
    [[ -f "$PREFS" ]] && cp -f "$PREFS" "$STATE/prefs.bak"
    rm -f "$CONFIG/cmd.txt"; echo 0 > "$STATE/next-id"

    # A Monado of ours in the other mode, or whose debug window (the qwerty driver's only input)
    # was closed, is started again.
    if [[ -f "$STATE/monado-ours" && "$(systemctl --user is-active monado.service)" == "active" ]]; then
        local want=0 has=0
        [[ "${QWERTY:-0}" == 1 ]] && want=1
        systemctl --user show-environment | grep -q '^QWERTY_ENABLE=1' && has=1
        if [[ $want != "$has" ]] || { [[ $want == 1 ]] && ! xwininfo -root -tree | grep -q '"Monado! '; }; then
            systemctl --user stop monado.service; rm -f "$STATE/monado-ours"
        fi
    fi
    if [[ "$(systemctl --user is-active monado.service)" != "active" ]]; then
        # QWERTY=1: Monado's qwerty driver, a headset and two controllers driven by keyboard and
        # mouse in its debug window (docs/TESTING.md, "Keyboard and mouse headset"); else its
        # simulated headset, which stands still.
        if [[ "${QWERTY:-0}" == 1 ]]; then
            systemctl --user unset-environment SIMULATED_ENABLE
            systemctl --user set-environment QWERTY_ENABLE=1 XRT_DEBUG_GUI=1 XRT_COMPOSITOR_FORCE_XCB=1
        else
            systemctl --user unset-environment QWERTY_ENABLE XRT_DEBUG_GUI
            systemctl --user set-environment SIMULATED_ENABLE=1 XRT_COMPOSITOR_FORCE_XCB=1
        fi
        systemctl --user start monado.service && touch "$STATE/monado-ours"
        sleep 1
    fi

    : > "$LOG"
    ( cd "$game" && exec env SteamAppId=346010 SteamGameId=346010 BESIEGEVR_RUNTIME="$MONADO_JSON" BESIEGEVR_CMD=1 \
        BESIEGEVR_TEST_NOWORKSHOP="$([[ "${WORKSHOP:-0}" == 1 ]] && echo 0 || echo 1)" \
        ./run_besiegevr.sh ./Besiege.x86_64 -screen-fullscreen 0 -screen-width 1920 -screen-height 1080 "${args[@]}" \
        > "$STATE/game.out" 2>&1 ) &
    local t0=$SECONDS
    if GRACE=20 wait_log 'BesiegeVR\] [0-9.]+ test: started in' 180 >/dev/null; then
        move_windows
        [[ "${QWERTY:-0}" == 1 ]] && echo "qwerty: click into the window \"Monado! ...\" (under the game) and keep it focused: it takes the keys and mouse; do not close it"
        echo "ready in $((SECONDS - t0)) s: $(grep -aoE 'test: started in .*' "$LOG" | head -1)"
    else
        echo "the game did not settle; see $LOG" >&2
        return 1
    fi
}

cmd() {
    [[ -n "$(test_pids)" ]] || { echo "no test game running (tools/testgame.sh start)" >&2; return 2; }
    local id; id=$(( $(cat "$STATE/next-id" 2>/dev/null || echo 0) + 1 )); echo "$id" > "$STATE/next-id"
    printf 'c%s %s\n' "$id" "$1" > "$CONFIG/cmd.tmp" && mv -f "$CONFIG/cmd.tmp" "$CONFIG/cmd.txt"
    local line rc
    line=$(wait_log "cmd (done|failed) c$id:" "${2:-90}"); rc=$?
    collect
    # What the command logged (dumps, clicks, trees), from its start to its end.
    awk -v s="cmd start c$id:" -v e="cmd (done|failed) c$id:" 'index($0, s) {on=1} on && /BesiegeVR\]/ {print} on && $0 ~ e {exit}' "$LOG" \
        | sed -E 's/^\[BesiegeVR\] //' | grep -vE "cmd (start|done) c$id:" | head -"${LINES_MAX:-60}"
    [[ $rc -eq 0 ]] || return $rc
    echo "$line" | grep -q "cmd done" || { echo "$line" >&2; return 1; }
}

shot() {
    local name="${1:-shot-$(date +%H%M%S)}" full="$STATE/full.png"
    spectacle -b -n -f -o "$full" >/dev/null 2>&1 || { echo "spectacle failed" >&2; return 1; }
    # The Monado window as move_windows placed it (right 0.58 of the screen, top 0.62), halved:
    # its left eye only, or `both` eyes; `full` keeps the whole desktop, shrunk to a quarter.
    if [[ "${2:-}" == "full" ]]; then
        convert "$full" -resize 25% "$OUT/$name.png"
    elif [[ "${2:-}" != "both" ]]; then
        convert "$full" -crop 29%x62%+"$(identify -format '%[fx:int(w*0.42)]' "$full")"+0 +repage -resize 50% "$OUT/$name.png"
    else
        convert "$full" -crop 58%x62%+"$(identify -format '%[fx:int(w*0.42)]' "$full")"+0 +repage -resize 50% "$OUT/$name.png"
    fi && echo "$OUT/$name.png"
}

# Moves the X pointer onto the game window at a game pixel (2560x1440 by default, top left), and
# clicks with a third argument: where a controller's ray would put the mouse. XTest through ctypes.
xclick() {
    local gx="$1" gy="$2" click="${3:-}" gw="${GAME_W:-2560}" gh="${GAME_H:-1440}" win X Y W H
    win=$(xwininfo -root -tree | grep '"Besiege": (' | awk '{print $1}' | head -1)
    [[ -n "$win" ]] || { echo "no Besiege window" >&2; return 1; }
    eval "$(xwininfo -id "$win" | awk '/Absolute upper-left X/{print "X="$4} /Absolute upper-left Y/{print "Y="$4} /Width:/{print "W="$2} /Height:/{print "H="$2}')"
    python3 -I - "$((X + gx * W / gw))" "$((Y + gy * H / gh))" "$click" <<'PY'
import ctypes, sys, time
x11 = ctypes.CDLL("libX11.so.6"); xt = ctypes.CDLL("libXtst.so.6")
x11.XOpenDisplay.restype = ctypes.c_void_p
d = ctypes.c_void_p(x11.XOpenDisplay(None))
xt.XTestFakeMotionEvent(d, -1, int(sys.argv[1]), int(sys.argv[2]), 0); x11.XFlush(d)
button = {"c": 1, "up": 4, "down": 5}.get(sys.argv[3], 0)
for _ in range(1 if button == 1 else 3 if button else 0):
    time.sleep(0.2)
    xt.XTestFakeButtonEvent(d, button, 1, 0); x11.XFlush(d); time.sleep(0.15)
    xt.XTestFakeButtonEvent(d, button, 0, 0); x11.XFlush(d)
x11.XCloseDisplay(d)
PY
}

stop() {
    local p
    for p in $(test_pids); do kill "$p"; done
    for _ in 1 2 3 4 5 6 7 8 9 10; do [[ -z "$(test_pids)" ]] && break; sleep 0.5; done
    for f in settings.txt panes.txt; do [[ -f "$STATE/$f.bak" ]] && cp -f "$STATE/$f.bak" "$CONFIG/$f"; done
    [[ -f "$STATE/prefs.bak" ]] && cp -f "$STATE/prefs.bak" "$PREFS"
    rm -f "$CONFIG/cmd.txt" "$CONFIG/cmd.tmp"
    collect >/dev/null
    if [[ -f "$STATE/monado-ours" ]]; then
        systemctl --user stop monado.service
        systemctl --user unset-environment SIMULATED_ENABLE QWERTY_ENABLE XRT_DEBUG_GUI XRT_COMPOSITOR_FORCE_XCB
        rm -f "$STATE/monado-ours"
    fi
    echo "stopped; config put back"
}

case "${1:-}" in
    start) shift; start "$@" ;;
    cmd) shift; cmd "$@" ;;
    wait) shift; wait_log "$@" ;;
    shot) shift; shot "$@" ;;
    move) move_windows ;;
    xclick) shift; xclick "$@" ;;
    log) grep -a 'BesiegeVR\]' "$LOG" | tail -"${2:-30}" ;;
    stop) stop ;;
    *) sed -n '3,19p' "$0"; exit 1 ;;
esac
