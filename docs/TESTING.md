# Testing without a headset

Everything runs in the game now: start Besiege through `run_besiegevr.sh`, with the runtime
named in `BESIEGEVR_RUNTIME` (a manifest path, `monado` or `steamvr`) and switches for
measuring in `BESIEGEVR_OPTIONS` (`projection-eyes`, `eyes-at-focus`, `no-menus`,
`no-controllers`, `runtime-models`, `test-pointer`, `latency-ms=N`). Controllers are not
drawn unless `drawControllers true` is in settings.txt; `runtime-models` then asks the runtime
for its own models (off by default). From a shell, in the
game folder:

```sh
SteamAppId=346010 SteamGameId=346010 BESIEGEVR_RUNTIME=/usr/share/openxr/1/openxr_monado.json ./run_besiegevr.sh ./Besiege.x86_64
```

Started from a shell, not Steam, Besiege needs `SteamAppId` and `SteamGameId`: without them it
logs "Steam is not initialized" and the level editor never loads.

`BESIEGEVR_TEST_KNOB=<degrees a second>` holds the time knob as the left grip would, turning
steadily (negative: slower); the dial (`VRTimeKnob`) and the time-scale arc move together.
`BESIEGEVR_TEST_RATE=1` gives the mod the headset's rate as SteamVR does while frames are missed (half
or a third of it for 0.3 s of every second); `60@32` also sets the headset to 60 Hz 32 s after the
start. The game must stay `held to` the full rate in the stats.
`BESIEGEVR_AIM_AT=<object>` aims the world pointer from the head at that object (its collider's
centre, else its position) with no controller, and every 2 s logs the pointer pixel, the ray's hit
through each eye camera and what Unity's own mouse events hit (`SendMouseEvents.m_LastHit`). The
game picks with the real mouse: move it onto the logged pixel (XTest), with the Monado window
moved off that pixel first. `BESIEGEVR_TEST_BACKS` shows every menu's back image without turning
the quad, so the back can be seen with Monado's still head.

With `BESIEGEVR_OPTIONS=test-pointer` the plugin itself parks the mouse on the pointer pixel, as
a controller would; a click then goes where the world pointer aims. A campaign level was opened
that way: `BESIEGEVR_CLICK_ISLAND=LevelSelect2 BESIEGEVR_AIM_AT=Surrounded`, then an XTest left
click (no xdotool on the test machine: `XTestFakeButtonEvent` through ctypes). Its opening title
(`LevelTitle`) shows for about 3 s from 2 s after the click.

`BESIEGEVR_TEST_WIN=<seconds>` wins the level that long after it loads: it starts the simulation and reports every objective met, so Besiege runs its own win screen (stamp, figures, buttons), with no machine and no controllers. Cottage, through `BESIEGEVR_CLICK_ISLAND=LevelSelect BESIEGEVR_CLICK_LEVEL=Cottage`, shows it about 75 s after launch. `BESIEGEVR_TEST_WIN_AGAIN=<n>` then stops the simulation 8 s after each win and wins again 4 s later, n more times: the panel's rectangles (`win panel rect`) and the figures' places (`LogWin`) must repeat win for win.

`BESIEGEVR_TEST_PAD="bits@seconds[~hold];..."` holds raw controller inputs (PROTOCOL.md's offset 280: 4 left X, 8 left Y, `<<16` for the right hand); `8@55~10` holds left Y for 10 s, and with `BESIEGEVR_TEST_STICK=0.9,0` the world grows (`scale` in the log when Y is let go), with `0,0.9` the camera zooms in (`zoom:` lines with `BESIEGEVR_TRACE_HOVER=1`). The stick is held from the start, so before Y it turns or raises the view. `BESIEGEVR_TEST_DRAG=<seconds>` drags the first value box shown (open one first: `"BESIEGEVR_CLICK_UI=~Translate Tool"`) 400 px right over 3 s every 6 s and logs `value drag test: let go at …, snap position …`. `BESIEGEVR_TEST_SKINS=<seconds>` opens the Paint tool's skin list (`SkinPaintTool.Open`) and logs its packs and pages. `BESIEGEVR_TEST_KEYMENU=Joystick7Button16,...` shows controller inputs in the machine keys menu with their labels. `BESIEGEVR_TEST_MODEL=1` draws the runtime's controller models as last saved under SteamVR (`controller-left.bvrm`, `controller-right.bvrm` in the config folder, written whenever the runtime hands one over), held 45 cm ahead of the head when the runtime has no controllers (Monado's simulated headset). `BESIEGEVR_DUMP_EYE=<seconds>,...` writes the left eye's render to `eye-<seconds>.png` in the config folder at those times since start, and logs where each drawn controller is in that eye's view (viewport x, y and depth: a negative depth is behind the eye). The Monado window lies under the fullscreen game, and `xwd` of it returns an old picture: compare eye dumps, not window captures, when the world view must change. An eye dump has no menus (the plugin adds them as layers); to see menus as the headset does, start the game windowed (`./run_besiegevr.sh ./Besiege.x86_64 -screen-fullscreen 0 -screen-width 1920 -screen-height 1080`), move the Monado window beside it and screenshot the desktop. Unity saves that resolution in its `prefs` (`~/.config/unity3d/Spiderling Games/Besiege/prefs`): back it up first and put it back after. Moving or resizing the game window while a level loads has hung the game: wait until it has loaded. `BESIEGEVR_TEST_HANDS=<degrees>` (plugin) holds both hands still in front of the head when the runtime has none, pointing that many degrees up (-30 without a number), so menus docked to a hand show: `BESIEGEVR_TEST_HANDS=20 BESIEGEVR_CLICK_UI="~Paint Tool" BESIEGEVR_TEST_SKINS=95` shows the Paint tool's skin list on the left hand. The plugin logs each popup's rectangle, anchor and grown centre (`popup ...` in vr.log) while `BESIEGEVR_TEST_SKINS` is set. `BESIEGEVR_TEST_DRAG_PATH=<part>` drags the first box whose place in the scene holds that (`DivisionFields/PositionSnap`: the level editor's), and `BESIEGEVR_TEST_DRAG_PX=-500` drags left instead of 400 px right. To click something in a menu as the controller would, move the X pointer onto the game window with XTest (the window maps to the game's pixels by its size) while `BESIEGEVR_TEST_HANDS` points the hands at the world: a skin in the Paint tool's list picks it (`skins list: ... skin <path>` under `BESIEGEVR_TEST_SKINS`). Keep the game alive (`SHOTS`) until the click is done. `BESIEGEVR_TEST_MAPPER=<seconds>` adds a wheel above the machine and opens Besiege's block mapper on it (modify tool, the wheel selected, `AdvancedBlockEditor.CheckShowBlockMapper`); with `BESIEGEVR_TEST_DRAG` a few seconds later the drag takes the mapper's first box and logs which rulers' line it used (`value drag: blocks.txt: Wheel / Acceleration ...`). `BESIEGEVR_DUMP_FIELDS=1` (at `BESIEGEVR_DUMP_AT`, default 30 s) logs every number field of every block (each placed once far above the machine and removed) and, in the level editor, of every level object (each added once): `field block Wheel / Speed (key speed): slider 0..2 = 1`. Rulers/blocks.txt and level-objects.txt were made from it.

`BESIEGEVR_TEST_KEYS="bits@seconds[~hold];..."` presses the controllers' Besiege keys for half a second (or `hold` seconds) that many seconds after the controllers start (bits as in PROTOCOL.md's offset 272: 1 Space, 2 Escape, 4 Delete, 8 F1, 32 Left Shift; 1024 holds the right stick, `1024@110~3` shows the recenter dial from 111 s and taps F1 at 112 s); Player.log logs each (`controller key Space down`). In Cottage, `1@100;1@112` starts and stops the simulation and `2@128;2@136` opens and closes the Home menu (`modal window open` in vr.log). Monado runs under Wayland here: capture its window with `xwd -id` (from `xwininfo -root -tree`), not `import -window root`.

`BESIEGEVR_TEST_STICK=x,y` holds the right stick on the title (both from -1 to 1): the planet and the worlds on their orbits turn together, at one size; on a world's islands y zooms on the island's middle.

`BESIEGEVR_CLICK_UI=ACHIEVEMENTS` (with `BESIEGEVR_CLICK_AT=<seconds>`) opens the achievements on the title. Variables for a test script are best passed through `env`: an expanded `$VARS` before the command is not taken as assignments, and the game does not start.

Besiege's drag god tool, with `BESIEGEVR_AIM_AT=StartingBlock` and the level simulating: `cmd 'drag on'`, `xclick`
onto the pointer's pixel (the `aim test` line), `cmd 'drag hold'` grabs the block, `cmd 'aim HUD'` turns the ray
elsewhere and pulls it, `cmd eye` shows the mark, `cmd 'drag release'` lets go.

`BESIEGEVR_TRACE_HAPTICS=1` logs every vibration: by name in Player.log, as played (hand, amplitude, Hz, the
runtime's answer, 0 is success) in vr.log. Monado's simulated controllers take them, so no headset is needed to
see that one plays. `BESIEGEVR_TEST_SWING=1` with `BESIEGEVR_TEST_GOD=bats` swings the right sword through the
machine once a second while it simulates.

`BESIEGEVR_TRACE_HOVER=1` logs every 2 s the block under the mouse (`AddPiece.HoveredBlock`),
whether Besiege thinks the interface covers it (`hudOccluding`, `IsPointerOverGameObject`) and the
mouse, Besiege's progress bar and win condition (`progress: …`), on the title what the eye is
moved onto (`title view: focus …, shift …, push …`), and on a world's islands each level's hit
box and how many of 25 rays from the eye over that box reach it (`islands: <level> takes …`).
`BESIEGEVR_DUMP_TREE=big` lists the renderers over 20 units wide (sea, sky, fog volumes).
Monado's simulated window opens over the middle of the screen and takes the pointer there: move
it aside (`XMoveWindow`) before clicking the game through XTest. `BESIEGEVR_CLICK_ISLAND` takes
`LevelSelect` (Ipsilon), `LevelSelect2` (Tolbrynd), `LevelSelect3` (Valfross), `LevelSelect4`
(Krolmar) or `LevelEditor` (the level editor straight from the title, scene `MasterSceneMultiplayer`,
building a machine; nothing has to be hosted, and level objects are there to place and select); `BESIEGEVR_CLICK_LEVEL=<LoadALevel object>` then clicks that level 8 s
after the islands load (Ipsilon's first is `Cottage`). For the progress arc: Cottage, load the
machine `1st_level_test` and start it, which wins the level.
`BESIEGEVR_TRACE_HOVER=buttons` adds where each tool button's collider is, in the game's pixels.
`BESIEGEVR_TRACE_SUB=1` logs why a small button in a big one's corner was not given that corner
(`VrSubButtons`); the ones given it are always logged, with what a ray through the far corner meets.
`BESIEGEVR_TEST_KEYMENU=Keypad4,UpArrow,Mouse0,...` (KeyCode names) gives the machine keys menu those
keys when the simulation starts (press Play with `BESIEGEVR_TEST_KEYS="1@70~0.2"`).
`BESIEGEVR_TEST_GOD=wind|meteor|sun` uses that god tool at the machine from 10 m while it simulates
(a meteor every 3 s); the log counts the wind's bodies every 2 s and names each meteor's target.
`BESIEGEVR_TEST_METEOR_NEAR=0.08` brings meteors in from close by, so the fire, smoke and veins can be
seen in `cmd eye` pictures (twelve in a row catch one falling); the log gives the meteor's mass.
`BESIEGEVR_DUMP_PREFABS=1` (with `BESIEGEVR_DUMP_AT`) logs every level object Besiege keeps, with its
category, ID, DLC and its fire, explosion and physics parts.
`BESIEGEVR_TEST_RESET=<seconds>` clicks the VR MOD tab's "Menu window positions" that long after it
shows (open the tab with `BESIEGEVR_CLICK_UI="HUD Cam/AlignTopRight/OPTIONS;~BesiegeVR Tab"`).
`BESIEGEVR_TRACE_HOVER=blocks` adds the block bar's buttons the same way and every raised part's
content and tile; hover one (times 1.5 in a 4K window) and the block's card rises. Monado's
window and the game window are captured whole with `spectacle -b -n -f -o <file>` (ImageMagick's
`import` of the root and `xwd` of the game's GL window failed under XWayland).
The window shows the menus packed, not where the game has them, so click those (times the
window's size over the game's, 1.5 for a 2560 × 1440 game in a 4K window), not what the window
shows. A tool button, then a block, then `BESIEGEVR_AIM_AT` on that block logs Unity's mouse
events hitting the move handles (`YZ@3D Hud Cam`).

`BESIEGEVR_DUMP_TREE` lists objects under each `;`-separated name (`HUD Cam/TITLE BIT`, or
`cameras` for every camera, `colliders` for every enabled collider with its bounds) at `BESIEGEVR_DUMP_AT` seconds (default 30), inactive ones marked
`(off)`, each renderer with its layer, material, shader, text and place on screen. With
`BESIEGEVR_RUNTIME=/nonexistent.json` this runs flat, no headset needed.

Two switches for the mod, to test without clicking: `BESIEGEVR_LOAD_LEVEL` loads a scene (its
name, e.g. `BARREN EXPANSE`, `CREDITS`, or build index) 20 s after the start and once the
title has loaded (a slow start was still in `INITIALISER` at 20 s, and the switch did nothing), and `BESIEGEVR_STATS_EVERY=15`
logs `vr stats` every 15 s; with `BESIEGEVR_PROFILE=1` as well, the mod's main-thread time by
section (ms a frame: `detect`, `fan.apply` and its `fa.*` parts, `eyes`, `ui.*`, `titlefx`...).
With `BESIEGEVR_PROFILE=alloc` instead, each section also shows the kilobytes it allocated a frame (`/13k`;
the heap read at every mark was suspected in a level-load crash, so plain profiling leaves it out), and every frame over 1.5
times the target is logged as `spike:` with its sections and whether a garbage collection ran
in it; `stats frames:` gives the shortest and longest frame, the long ones, collections and the
heap ([STUTTER.md](STUTTER.md)).
Measured under Monado on the test machine (Cottage with a machine loaded, December 2026): fan.apply
2.7 ms, eyes 2.7 ms, an interface render 4.4 ms every second frame, menus 1.1 ms, one or two
collections in 5 s; on the islands menus 0.4 ms.

Clicking through Besiege's own buttons, so the game's own paths run (the level editor loads
asynchronously only that way): `BESIEGEVR_CLICK_ISLAND` presses a title island or start
button by its `levelToLoad`, or `LevelEditor` for the level editor's button;
`BESIEGEVR_CLICK_UI` presses buttons by path (`;`-separated), each once when it shows, not
before `BESIEGEVR_CLICK_AT` seconds (default 20): uGUI ones through `onClick`, Besiege's
`UIButton`s (the options window's tabs, which take clicks from their own raycast in LateUpdate)
through their private `_InvokeOnClick` (and a `UIButtonExtended`, symmetry's Placement, Select and
Erase, which acts on the press, through `_InvokeOnDown` too: `~Advanced/Erase` switches Erase), Besiege's mesh ones (anything with a collider or a
ClickBehaviour) by sending the mouse messages and `OnClicked`
(`HUD Cam/AlignTopRight/ACHIEVEMENTS` opens the achievements list, `Mover/MAIN/SANDBOXES` the
sandboxes, `HUD/TopBar/Align (Top Right)/SettingsContainer/SettingsButton` the settings
fold-out in a level). A uGUI `Toggle` is switched on. The level editor, hosted over LAN with
nothing on Steam: `BESIEGEVR_LOAD_LEVEL=MasterSceneMultiplayer`, then (Besiege 1.91's
`MultiverseUINew`, full paths) `Canvas/MultiverseMenu/MultiverseUINew/tabs/host`,
`…/host/config/Connection Methods/LAN` and `…/host/host`; it hosts on port 7777. `BESIEGEVR_TEST_WIN`
presses Play there. A second player is a second game on this machine, flat, with a config folder of its
own (`XDG_CONFIG_HOME`: its `besiege-vr` folder, Unity prefs and Player.log), started through
`run_besiegevr.sh` with `BESIEGEVR_RUNTIME=/nonexistent.json BESIEGEVR_TEST_NOWORKSHOP=1
BESIEGEVR_LOAD_LEVEL=MasterSceneMultiplayer BESIEGEVR_CLICK_UI='…/tabs/direct connect;…/direct
connect/config/Connection Methods/LAN' BESIEGEVR_TEST_JOIN=127.0.0.1:7777` (fills the join tab's
address and joins). `BESIEGEVR_TEST_HOST=1` presses the create tab's Host once its LAN choice is on (with
`BESIEGEVR_CLICK_UI=…/tabs/host`): never Steam or Playfab, which would open a server on the account. A
host with Workshop mods (`BESIEGEVR_TEST_NOWORKSHOP=0`) and a client without them bring up the mods
question; never press its "match mods and join" or Install, which subscribe the account to Workshop
items (`tools/testgame.sh xclick x y` without `c` only moves the pointer: hover with that). The join with
no host brings up the "connecting..." and "connection timed out!" notice (`Multiverse_Notice`).
Without any server: `BESIEGEVR_LOAD_LEVEL=MasterSceneMultiplayer tools/testgame.sh start title`, then the
commands `mismatch` (the mods question, no mods listed) and `notice [text]` (Besiege's bottom notice,
by default the restart line a disabled mod shows there).
`BESIEGEVR_OPTIONS=test-sway` with eye dumps shows whether the multiverse's world holds still. `tools/testgame.sh start` refuses while another Besiege runs: start the VR game first, with a late
`BESIEGEVR_CLICK_AT` for its join. `BESIEGEVR_TEST_MPINPUT=1` logs every 5 s each player's machine and whether its
key controller is the one analogue amounts apply to. Do not press anything in the server browser:
it lists public servers. `+parent/child` switches on an
inactive child instead (it stays wherever it was put: the settings fold-out came up off screen
that way; click its button instead). The paths are pressed in order: a later one waits until the earlier ones
are done. A button whose collider is on a child is clicked through that child.
`~/.cache/besiegevr-test/runflat.sh` (the test machine's) starts the game without VR
(`BESIEGEVR_RUNTIME=/nonexistent.json`), to see how flat Besiege shows something. The Monado window
is best captured by its own content (`import -window <id>`, the id from `xwininfo -root -tree`, caption
"Monado"): a desktop screenshot shows whatever covers it. To click a menu as the ray would, move the X
pointer with XTest onto the game window at a game pixel (the window maps to the game's 2560 × 1440 by its
size) while `BESIEGEVR_TEST_HANDS` points the hands into the world; `clickseq.sh` there does a list of
`x,y` or `x,y,c` (click) points and grabs the Monado window after each. Positions of the fan's parts
read while they are moved for drawing (in a render or at end of frame) are where they are drawn, not
where they take clicks: a click settles it.
`BESIEGEVR_DUMP_TREE` also takes `type:Name`, every object carrying a component of that type.
For 40 s after such a click
the mod logs slow frames and every change of the loading flags.

To see the level editor in the simulated headset: pin `TopBar`, `BottomBar` and `Snap_left` in
front of the head in `panes.txt` (back it up), start with `BESIEGEVR_CLICK_ISLAND=LevelEditor`,
wait a minute, move the pointer with XTest (window pixels: the editor list is at about
x 60-760, y 240-1900 in a 4K window), enlarge Monado's window (it opens at 640x360) and
screenshot it. Check with the pointer on the editor list as well as off it: the bars lie under
the list in the window. With the pointer on an item (about 265, 1110) or a block in the bar,
the log's `menus:` line lists `Model_L` and `Model_R`, and the window's picture shows the item
twice, turning, from two slightly different angles: the 3D preview's halves.

The plugin's messages go to `~/.config/besiege-vr/vr.log`; the mod's to `Player.log`
(`~/.config/unity3d/Spiderling Games/Besiege/Player.log`, grep `BesiegeVR`):
`headset connected`, `rendering VR`, the camera/canvas dump, and `first eyes: ... cameras: ...`.
Stop a test game with `pidof Besiege.x86_64 | xargs -r kill`, never `pkill -f` with a
pattern the shell's own command line contains (it kills the shell).

Do not copy a new `libbesiegevr.so` over the installed one while a game runs: the game has it
mapped, and overwriting it in place crashes it. `install.sh` warns when Besiege is running.

## 0. A test game kept running (the fast way)

`tools/testgame.sh` starts one windowed test game on Monado's simulated headset and drives it with
commands, so one launch serves many checks instead of a restart (a minute or more) for each:

```sh
tools/testgame.sh start editor            # or: title, scene <name> (scene 1 is Cottage); env from the caller
tools/testgame.sh cmd 'click ~Translate Tool'
tools/testgame.sh cmd 'hover ~Advanced/Erase'
tools/testgame.sh cmd 'panes TopBar'      # pane-TopBar-c<id>.png in ~/.cache/besiegevr-test/out
tools/testgame.sh cmd 'eye'               # the left eye's render
tools/testgame.sh shot symmetry           # the headset's left eye from the Monado window, halved (both, full)
tools/testgame.sh cmd 'scene LevelSelect'; tools/testgame.sh cmd 'click ~Cottage'; tools/testgame.sh cmd 'settle 1'
tools/testgame.sh stop                    # quits the game, puts settings.txt, panes.txt and prefs back
```

Commands (`VrTestCommands`, read from `cmd.txt` in the config folder every quarter second while
`BESIEGEVR_CMD=1`): `click <paths>` and `hover <path>` (the `BESIEGEVR_CLICK_UI` syntax; `unhover`,
`forget`), `panes <text>`, `eye`, `tree <roots>` (the `BESIEGEVR_DUMP_TREE` roots), `scene <name or
index>`, `settle [scene]`, `vr <args>`, `set <NAME> <value>` (for switches read when used), `wait
<seconds>`, `texture <name>` (every loaded texture of that name, `~part` for a part of it, written to the
config folder as PNG with alpha), `quit`. Each logs `cmd start <id>`, then `cmd done <id>` or `cmd failed <id>: why`; `cmd`
waits for that, prints what the command logged and moves the dumps to the out folder. `wait '<regex>'`
waits for any line of the run's Player.log; `log` shows the mod's last lines; `move` puts the windows
side by side again (KWin, by fractions of the screen: the desktop is scaled 1.7 on the test machine).
`where <path>` logs each active match's click area in game pixels (top-left origin), to click it
for real with `xclick`: `click` calls the button's handler and skips Unity's mouse events and the
mod's collider placing, which is where clicks through overlapping menus go wrong. A one-frame XTest
press can be missed; press and hold a few frames (a press, 0.2 s, release) when a click must land.
The game window itself, menus packed as the plugin takes them, is captured with
`import -window <id>` of the `"Besiege"` window (`xwininfo -root -tree`).
`call PlayButton.OnClicked` does not start a simulation in Cottage or the level editor; press Space
with `BESIEGEVR_TEST_KEYS="1@22~0.3"` (bit 1, at 22 s: the scene must have settled). In the level
editor (MasterSceneMultiplayer) `StatMaster.levelSimulating` stayed false in the one try made: test the god
tools in a level (`start scene 1`).
`BESIEGEVR_TEST_GOD=bats` switches the swords on only once the level simulates, as a player does, and
logs the machine's first body each second (`god test: swords, StartingBlock at ... speed ...`): its speed
must stay near 0 (with `BESIEGEVR_TEST_HANDS`, or there are no hands to hold them).
`BESIEGEVR_TEST_ENTITY=<id or name>@<seconds>` (`start editor`) adds that level object (1002 or `Hut`;
an unknown name logs every object's name and id; `IpsilonSwordKnightV2` has a list long enough to scroll) by the
machine and opens it in the level's modify tool (`LevelEditor.OpenBlockMapper`, private): its mapper is
`BlockMapper`, at game pixels 1672,152 584x821; hover a part with `xclick` and dump `panes Mapper`.
`vr off` then shows Besiege's own 2D window to compare with. `cmd 'scroll 1'` puts every open
`UIScrollbar` list at its bottom (0 the top) and logs its range: at or under 0 the list fits its window,
and neither Besiege's wheel nor the mod's drag scrolls it.
`BESIEGEVR_TEST_GOD=wind` blows from just below the head, so its dust is seen going out, 5 s of every
8 ("god tool: wind starts/stops" in the log); with `BESIEGEVR_TRACE_WIND=1` the fronts are logged. Seen
from the head, most of the ribbons' length on screen is their first few metres, so the tail front
seems to take them all in a third of a second.
`BESIEGEVR_TEST_OFFSKINS=1` acts as if the pointing ray were on a bar but off the block bar's open
skin list (PROTOCOL bit 19 clear): with the list open (`click ~LogBlock (1)`, `call
PrefabVisualUI.Open`), a held XTest press on the info button (`where ~Buttons/INFO`) must close the
list and open the info panel.

What makes it fast, measured December 2026 (187 Workshop subscriptions):
- Besiege's own arguments open a scene without the title: `+dedicated 3 +leveleditor_only` (what its
  level editor button passes) has the level editor ready 22 s after launch, against about 45 s through
  the title; `+load_scene 1` has Cottage ready in 13 s, against about 75 s through title, islands and
  level click. `start` passes them.
- `BESIEGEVR_TEST_NOWORKSHOP=1` (the loader; `start` sets it unless `WORKSHOP=1`) skips the Workshop
  mods, 5 s of the start here; mods in `Besiege_Data/Mods` still load.
- The test switches start once the scene has settled (no loading flag for `BESIEGEVR_TEST_SETTLE`
  seconds, default 1), not at a fixed 20 s; `BESIEGEVR_CLICK_AT` defaults to that moment and
  `BESIEGEVR_CLICK_LEVEL` clicks `BESIEGEVR_CLICK_LEVEL_AFTER` (default 3) seconds after the islands load.
- Every mod log line carries seconds since launch (`[BesiegeVR] 22.0 scene loading took 2.20 s`).
- Read pictures small: a pane dump or the eye is exact and small; `shot` crops to one eye and halves it.
  A desktop capture takes about a second (`spectacle`; the session is Wayland, `import -window root`
  fails).

Besiege's own debugging, looked into December 2026: little of it helps.
- `+developer` (after `--` in `start`) logs three times as much (1569 lines against 489 at the level
  editor): the mod loader's blacklist scan of every mod assembly (`[AssemblyScanner]`), the Workshop
  queries and `[ModManager::Start]`. Worth it only when the game's loader is the question. `+debug`
  changes nothing visible: it sets `StatMaster.isDebug`, read only together with `Debug.isDebugBuild`,
  false in the shipped player.
- SRDebugger 1.6 (StompyRobot's panel) ships in the game, enabled but not started (`AutoLoad` off, no
  entry code; once started, Ctrl+Shift+F1-F4 open its System, Console, Options and Profiler tabs and a
  triple tap bottom right opens it). `cmd 'srdebug'` logs its settings, `srdebug open` starts it and shows
  it, `srdebug close` hides it. Flat (`MONADO_JSON=/nonexistent.json tools/testgame.sh start`) it shows
  as Besiege's skin of the panel; in VR its canvas (`SRDebugger/SR_Canvas`) is converted but not reported
  as a menu, so it does not show. Its tabs: system info, a log console, an empty Options tab (Besiege
  adds nothing), a frame profiler, and Report Bug, which sends a report and a screenshot to Spiderling:
  never submit it from a test. Player.log, `BESIEGEVR_PROFILE` and `vr stats` cover the rest.
- Besiege's console commands run from a test: `cmd 'console <line>'` (`help` lists them; `reload`,
  `loadlevel`, `timescale`, `stopsim`, `show_log_framenumber`); their answers go to the in-game console,
  not Player.log.

`start` takes `/tmp/besiegevr-game.lock` itself and the game keeps it while it runs; do not wrap it in
`flock` (the game inherits flock's lock and holds it, and a second `flock` waits for that game).

## 1. A simulated headset with Monado

Monado ships a simulated HMD and can show its compositor in a desktop window, which is
exactly what a headset would be sent: both eyes, the floating menus, the cursor.

Debian's package starts `monado-service` by **socket activation** (`monado.socket`, a
systemd user unit). Running `monado-service` by hand collides with it ("Failed to init
ipc main loop") and, on exit, deletes the socket file the unit is listening on — after
which nothing can connect until `systemctl --user restart monado.socket`. So configure
the unit instead of starting the service:

```sh
sudo apt install monado-service
systemctl --user set-environment SIMULATED_ENABLE=1 XRT_COMPOSITOR_FORCE_XCB=1
systemctl --user stop monado.service          # so the next client starts it with that environment
```

then start the game as above.

Name Monado's manifest even where Monado is the system's default: a user default in
`~/.config/openxr/1/active_runtime.json` (SteamVR's "Set as OpenXR runtime" writes one)
wins over `/etc/xdg`, and without `BESIEGEVR_RUNTIME` the plugin waits for SteamVR. Debian's
manifest, not `monado`, which finds a self-built Monado first.

`XRT_COMPOSITOR_NULL=1` instead of `XRT_COMPOSITOR_FORCE_XCB=1` runs the same with no
window, but at 20 Hz whatever is asked: no use for frame timing. For a 90 Hz headset add
`XRT_COMPOSITOR_DEFAULT_FRAMERATE=90` to the xcb compositor. Monado's simulated eye is
896 × 1007; `BESIEGEVR_OPTIONS=eye-size=2332x2284` makes the plugin ask for the G2's size
instead (Monado takes swapchains larger than its own maximum). `test-sway` in the same variable
turns the head 20 degrees each way every 4 s by itself: with Monado's still head the world must stay
put while the eye quads' edges swing, and a jump in a capture of Monado's window is a picture shown
at a pose it was not rendered with. The plugin's stats line counts `repeated eyes` (headset frames
that showed the last eyes again: the stutter when the head moves) and `waits uneven` (xrWaitFrame
returns more than half a period off). Put things back afterwards:

```sh
systemctl --user stop monado.service
systemctl --user unset-environment SIMULATED_ENABLE XRT_COMPOSITOR_FORCE_XCB XRT_COMPOSITOR_NULL XRT_COMPOSITOR_DEFAULT_FRAMERATE
```

`vr.log` has headset fps, game fps, requests, pose age, and copy/upload milliseconds every
5 seconds. What good looked like (TITAN Xp, 4K window, sandbox, Monado's window at 60 Hz):

```
[vr] OpenXR runtime: Monado(XRT) by Collabora et al '25.0.0+dfsg-2' 25.0.0
[vr] session running
[vr] 60 headset fps, 0 missed, slowest pass 2.6 ms, 55 game fps, 57 requests/s, pose age 2.4 frames (predicted 17 ms ahead), grab 0.1 ms, upload 0.3 ms, 2 menus, 0 groups, handed over 287 (10 replaced)
```

If headset fps falls below the display's rate, the frame loop is waiting on something;
it should only ever wait on the runtime.

## 2. Menus

On Monado (section 1), with the game in the level editor, `vr.log` reports `3 menus`: the top bar, the block bar and the Level Editor window. More than that
usually means an invisible menu got through (see `cellLooksEmpty` in `backend_unity_gl.cpp`);
`vr dump` in the console lists every menu the mod found, with its rectangle.

Monado's window stays behind a fullscreen Besiege: raise it before looking, and give
Besiege focus back before pressing keys, or they go to Monado.

To see menus Monado's still controllers would hold out of view, back up `panes.txt` and give
them lines of their own, e.g. `BottomBar 0 0 0 1 0 -0.3 -0.9 0 0 0 1 0.728` (in space, in front)
and `TopBar 1 0 0.12 0.9 0 0 0 0 0 0 1 0.728` (on the view); put the file back after. The pin dot
between each menu's handles is dark on the first and red on the second.

Not checked on Monado: the handles' clicks and grabs (its simulated controllers cannot press
buttons).

### The fanned bars and raised parts on Monado

How the toolbars were checked without a headset (December 2026):

- The simulated headset has no controllers, so the bars, docked to the controllers by
  default, never show: give `TopBar` and `BottomBar` a space-pinned line in `panes.txt` (anchor
  0) for the test, and remove it after so the docking default applies again.
- With VR on, the title screen is laid out for VR and cannot be clicked like the flat game:
  switch VR off (`Alt+V`), enter a level, switch it on.
- Monado's window opens at 640x360 and covers whatever is under it: enlarge it and move it off
  the part of the game window you point at, or the mouse hovers Monado instead of Besiege.
- A lift of a centimetre or two does not show in a flat screenshot. A build with lift 0 shows
  whether a raised part sits exactly in the gap it rose from; a 30 cm one, that it is drawn at all.

## 3. World pointing and frame rate

Without controllers, `BESIEGEVR_OPTIONS=test-pointer` makes the plugin point into the world where the
(simulated) head looks. In the console:

- `vr pick` logs the ray the game itself picks with and the controller's; `angle 0.00 deg`
  with matching origins means every world click follows the controller.
- `vr stats` twice, some seconds apart, reports the mod's frame rate, CPU time for menus,
  eyes and interface, the eye size, the menu scale, and which menus were seen in how many
  frames. Run it with the console closed in between: an open console is a menu too, and
  shrinks the others while it is open.

What good looked like (GTX 1660 Ti, 4K window, level editor, Monado at 60 Hz):

```
[BesiegeVR] stats over 2163 frames: 132 fps, ... eyes 935 px, 4 menus at 1.00
[vr] 60 headset fps, 55 game fps, 134 requests/s, pose age 3.2 frames, grab 5.7 ms, upload 2.6 ms, 3 menus
```

(the separate helper's figures; the plugin's grab is the render-thread copy, well under 1 ms).

`vr eyescale`, `vr uirate`, `vr effects` and `vr screenui` switch the costly parts at run
time for comparisons; `no-menus` in `BESIEGEVR_OPTIONS` reads back the eyes only.

## 4. Controllers

Add simulated controllers to the same setup:

```sh
systemctl --user set-environment SIMULATED_LEFT=simple SIMULATED_RIGHT=simple
systemctl --user stop monado.service
```

Monado's log then lists `Simple Controller (Simulated)` for both hands. They hold still,
pointing ahead; if the ray lands on the panel, Monado's window shows the cursor dot and
**the desktop pointer jumps into the panel's region of the Besiege window** — that is the
plugin driving it through XTest. `BESIEGEVR_OPTIONS=no-controllers` keeps your mouse while
testing anything else.

Anything drawn into the game window lands in the headset too — MangoHud's bar shows in
the left eye.

## 5. HP Reverb G2 on Monado

Debian's Monado drives the G2 once SLAM is off (how, and what does not work:
[HP-Reverb-G2-V2-on-Linux](https://github.com/anton-scholten/HP-Reverb-G2-V2-on-Linux)). With the separate helper on it (before the plugin), level editor, TITAN Xp, 4K window,
eyes 1608x1608 (window-limited):

```
[helper] 90 headset fps, 81 game fps, 143 requests/s, pose age 3.0 frames, grab 6.9 ms, upload 0.3 ms, 3 menus
```

## 6. Started by Steam, beside SteamVR

Launch option `"<game>/run_besiegevr.sh" %command%`, no `BESIEGEVR_RUNTIME`.

- Without SteamVR: `vr.log` says `waiting for SteamVR; the game plays flat until it starts`,
  and the game is flat. Starting SteamVR: `SteamVR is running`, `session running`, VR on.
- Quitting from SteamVR's dashboard: the session ends, the mod switches VR off (`headset
  lost`), `vr.log` says `out of VR until SteamVR restarts`.
- A session lost and made again in one game: Monado as in section 1, then
  `systemctl --user stop monado.service` mid-way: `headset lost`, then `no headset session;
  trying again in 5 s`, and VR back once Monado is started again. (Checked with the
  separate helper; not yet with the plugin.)
- The level editor and a sandbox level load (checked December 2026, SteamVR): before
  `GLIBC_TUNABLES` in `run_besiegevr.sh` the level editor crashed (MODDING-NOTES).

## 7. In the headset: options, mods, title clicks, docking, pacing

What to look at after changing any of these; none of it can be seen without a headset.

- Title screen, OPTIONS and MODS: each opens as one whole floating window (`menus: ...
  OptionsMenu(...)` / `Mod_List(...)` in `Player.log`), not slices of it in other menus.
- Title screen, pointing at a planet or island with the controller: the hover label shows and
  the trigger loads it. Before the fix the pick stopped on `HUD Cam`'s click-catcher.
- Carry a menu by its bar with the right trigger and let go
  next to the left controller. `vr.log` says `<name> docked to the left controller`; it
  hovers above that controller and follows it. Carry it off and let go: full size, in space.
  `panes.txt` keeps 2 or 3 (or 4, 5 stacked one up) in the second field across a restart.
- Handles: point at a menu; a bar shows under it and a corner at its
  bottom right. Trigger on the bar carries it (let go by the other controller to dock it on top
  of what is docked there); trigger on the corner resizes it. Both bars start on the left
  controller, tools above blocks.
- Handles: thick enough to grab without aiming hard, round at the ends, lighter while the ray
  is on one and while it is held; the menu's own bottom-right buttons still take clicks.
- Title screen: the logo and the top-right and bottom-right corner menus float with no black
  behind them, text edges clean. The level editor's object list, options and the title's
  corner buttons: the button under the ray rises towards you, as on the toolbars.
- Controllers: the runtime's G2 model (SteamVR) is still drawn after entering a level, not the
  plain stand-in.
- Clicking LEVEL EDITOR on the title: a white ring turns a metre ahead until the editor shows;
  clicks during it do nothing.
- Level editor: tips and the raised icon of the object list stand on a dark rounded card.
- Escape in a level: the pause menu opens straight ahead, and its OPTIONS can be clicked where
  the block fan overlaps it in the window. The wrench on a block: the mapper opens ahead, and
  neither bar loses a strip of itself to it.
- `panes.txt` keeps a menu's place once it has one: a line saved by an older build (e.g.
  `RETURN_TO_MENU` from before it opened in front) wins over the new default. Delete the line.
- Pacing: `vr stats` ends with `held to 90 fps (auto)` (or 45 after `game at .. fps ...: holding
  it to 45` in `Player.log`). `vr.log`'s `missed` column stays near 0;
  `vrcmd --stats` (see MODDING-NOTES) gives SteamVR's own dropped-frame count.

`BESIEGEVR_TEST_WALK=x,y,z` stands the player that far off on the islands (play-space metres, x and z
along the view), for a test of what is seen from there.

Box selection: `BESIEGEVR_TEST_BOX=<seconds>` sweeps a box at the machine every 6 s (held 5 s) from
where a right hand would be. In a level (`BESIEGEVR_CLICK_ISLAND=LevelSelect BESIEGEVR_CLICK_LEVEL=Cottage`,
with `BESIEGEVR_CLICK_UI=~Translate Tool` for Besiege's `CanDrag`) it selects blocks; with
`BESIEGEVR_CLICK_ISLAND=LevelEditor` it adds three huts and picks the level's move tool first, and
selects level objects. The log says `box select: opened with BlockSelectionTool` or
`EntitySelectionTool`, then `N in`; the eye shows the pyramid with its dashes and the selected outline.
`BESIEGEVR_TEST_INTERSECT=<seconds>` shows Besiege's intersection warning every second from then
(`IntersectWarning.Warning()`), as when a block is placed into another; the `menus:` line then has
`INTERSECT_WARNING`, and the eye shows it below the line of sight.

Rays and menus, traces:
- `BESIEGEVR_TRACE_RAY=1` logs every 2 s what the world pointer's ray meets (`ray trace: Main Camera
  60.9 m, hit LEVEL 1 COTTAGE/FloorBig`): a ray that ends near the hand ends on a collider there.
- `BESIEGEVR_TRACE_POPUP=1` (plugin) logs each popup's rectangle, anchor, grown centre and parent
  whenever one of them changes (`popup UpBottomBar_skins now ...`): a popup that moves in the
  headset shows here. `BESIEGEVR_TEST_PICKER=<seconds>` (or `BESIEGEVR_CLICK_UI=~SkinUIHolder/SkinSelectorUI`)
  opens the block bar's skin picker; with it set the mod logs the picker's rectangle whenever it
  changes and the renderers on its edges (`picker rect ... on its edges:`).
- Under `BESIEGEVR_TEST_SKINS` the Paint tool's list logs its page (`skins list: page 1`), its top
  row's click areas and drawn places, and, right after the click areas are put where drawn, every
  collider along the mouse's ray (`skins list ray: ... hits <path> [components] size ...@<distance>`).
  Unity's mouse events take the nearest. Clicking Prev and Next with `clickseq.sh` at their drawn
  places (logged as `top .../Custom/Next ... drawn at`) turns the page.
- `BESIEGEVR_DUMP_TREE=meshes:<text>` lists every loaded mesh and object whose name holds the text,
  with its size: what a model could be copied from (`meshes:sword` finds the level object
  `Props/Sword`).
- `BESIEGEVR_DUMP_PANES=<text>@<seconds>,...` writes every pane whose name holds the text, as packed
  into the window, to `pane-<name>-<seconds>.png` in the config folder (seconds since start): the
  picture the plugin shows, at full resolution, where Monado's window is too small to judge.
  `BESIEGEVR_TEST_PICKER_PAGES=<seconds>` turns the open block skin picker a page every 8 s from then
  (`PrefabVisualUI.NextPage`), e.g. with `BESIEGEVR_DUMP_PANES=skins@100,108,116`.
- `BESIEGEVR_TRACE_GOD=1` logs every 3 s each VR GOD button's click area on the screen and what a ray
  from its camera there meets first (the block bar's `MenuBG` took the lower row's clicks).
- `clickseq.sh` clicked the VR GOD buttons, but its moves over the open block skin picker never
  reached the game (`BESIEGEVR_TRACE_HOVER`'s `mouse` stayed 0,1440): hovering the picker is not
  tested from outside yet. Open the skins' "modify pack settings" with
  `BESIEGEVR_CLICK_UI="~SkinUIHolder/SkinSelectorUI;~CustomTop/Options (1);~Modify/ModifyIcon"`.
- `BESIEGEVR_CLICK_UI` takes `?~<path>` too: that object is held hovered from then on (`OnMouseOver`
  and `OnCursorOver` every frame), so Besiege's `Tooltip` on it shows its tip: a raised tip can be
  dumped with `BESIEGEVR_DUMP_PANES` (e.g. `?~Bar/PaintIcon` in a skin pack's settings).
- `BESIEGEVR_TRACE_RECT=<menu object name>` logs every renderer counted into that menu's rectangle
  (`VrPanes.MeshRect`) every 120 frames, with its rectangle: which part makes a window too large.

## The Windows build under Proton

Windows Besiege, kept apart from the Linux install: Steam's console (`steam://open/console`),
`download_depot 346010 346014`, which lands in
`~/.local/share/Steam/steamrt64/steamapps/content/app_346010/depot_346014`. Copy
`dist/besiege-vr-windows-x64/.` into it, add `steam_appid.txt` with `346010`, and start it in a
prefix of its own, inside Steam's runtime as Steam would:

```bash
cd ~/.local/share/Steam/steamrt64/steamapps/content/app_346010/depot_346014
STEAM_COMPAT_DATA_PATH=<scratch>/pfx STEAM_COMPAT_CLIENT_INSTALL_PATH=$HOME/.local/share/Steam \
SteamAppId=346010 SteamGameId=346010 PROTON_LOG=1 PROTON_LOG_DIR=<scratch> WINEDLLOVERRIDES="winhttp=n,b" \
<library>/steamapps/common/SteamLinuxRuntime_sniper/_v2-entry-point --verb=waitforexitandrun -- \
"<library>/steamapps/common/Proton 11.0/proton" waitforexitandrun "$PWD/Besiege.exe" \
-force-glcore -screen-fullscreen 0 -screen-width 1600 -screen-height 900
```

Logs: `<scratch>/pfx/pfx/drive_c/users/steamuser/AppData/Roaming/besiege-vr/` (loader.log, vr.log),
Unity's in `.../AppData/LocalLow/Spiderling Games/Besiege/output_log.txt`, Wine's in
`<scratch>/steam-346010.log`. Workshop mods load from the Linux library's workshop folder.
`pidof` does not see the game's process name reliably in the container; stop it by the pid `ps`
shows for `Besiege.exe` with the depot path.
Seen on 2026-12-18: loader, mod and plugin start, and the plugin takes the GL context. OpenXR does not:
Proton's `wineopenxr` waits for its SteamVR setup (`initialize_vr_data`), which fails without SteamVR,
so against Monado `xrCreateInstance` gives -51 (a Monado manifest pointing into `/run/host` changes
nothing). With SteamVR running the instance and the headset come through, and `xrCreateSession` fails
with -38: `wineopenxr` logs `Unhandled graphics binding type: 1000023000` (OpenGL on Win32). Proton
cannot run the Windows build's VR; this test covers the loading chain and the GL hand-off only.

## Trying the self-update

`tools/try-update.sh` packs the current tree (`tools/package.sh`) and arms a trial; start Besiege as
usual and the title offers "Besiege VR v9.9.9". UPDATE unpacks into `~/.cache/besiegevr-update-trial`,
not the game. The trial is read once; `tools/try-update.sh --clean` disarms it and removes the folder.
In a test game: click `HUD Cam/BesiegeVRWindow/Button0` (UPDATE), `Button1` (WHAT'S NEW), `Button2`.

## Keyboard and mouse headset

`QWERTY=1 tools/testgame.sh start [editor|title|scene <name>]` runs Monado's qwerty driver in place of
its simulated headset: a headset and two controllers moved by keyboard and mouse, with no SteamVR and
no headset. Monado's window shows the composited view, menus included; its debug window
(`Monado! ✨⚡🔥`, `XRT_DEBUG_GUI`) takes the keys and the mouse, and `move` puts it under the game and
focuses it; closed, nothing moves (`start` then starts Monado again). W A S D Q E move the head, a
right-button drag in that window turns it, and with left Ctrl held the keys move the left controller (all
checked); left Alt does the same for the right one (checked), and a left click there is the right controller's trigger
(checked; the middle button is its menu, by Monado's driver). There is one mouse pointer: the plugin moves it
onto the game where the ray is only when the ray's pixel changes and before each press, so nothing lights up
under the ray while the pointer is in Monado's window, but the click lands. The controllers
come through as WMR's (`microsoft/motion_controller`), located, so no arm model.
`BESIEGEVR_TEST_MODEL=1` draws the G2's saved models on them and `BESIEGEVR_TEST_BOUND=hp` shows the
G2's bindings panels.
