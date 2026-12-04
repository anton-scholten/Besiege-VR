# Testing without a headset

## 1. The link and the window, no OpenXR at all

```sh
./tools/install.sh
./tools/build-helper.sh
./helper/build/besiege-vr-helper --no-xr --snapshot /tmp/bvr.ppm
```

Start Besiege, enable the mod, enter any level. `--no-xr` serves a synthetic head
swaying ±25°, captures the window, and every 5 seconds prints how many game frames
carried a readable stamp and how old their pose was. Three seconds after the first
stamp it saves one captured frame to the `--snapshot` file (PPM; `convert` it to PNG).

What good looks like:

```
[helper] found game window 0x4400002, 3840x2160, depth 24, XShm
[helper] synthetic: 85 poses/s, ... requests total, 42 stamped game frames/s, pose age 6.6 frames
```

In `Player.log` (`~/.config/unity3d/Spiderling Games/Besiege/Player.log`), grep
`BesiegeVR`: `helper connected`, `rendering VR`, the camera/canvas dump, and
`first eyes: ... cameras: ...`.

- **0 stamped frames, requests climbing**: the stamp is not reaching the window, or
  the helper found the wrong window (its size is logged — compare with the mod's).
- **Requests stop climbing**: Besiege is paused, usually because another window has
  focus; see `Application.runInBackground` in `VrRig.SetActive`.

The title screen's cameras are all orthographic, so eyes there are only a smoke test.

## 2. A simulated headset with Monado

Monado ships a simulated HMD and can show its compositor in a desktop window, which is
exactly what a headset would be sent: both eyes, the floating panel, the cursor.

Debian's package starts `monado-service` by **socket activation** (`monado.socket`, a
systemd user unit). Running `monado-service` by hand collides with it ("Failed to init
ipc main loop") and, on exit, deletes the socket file the unit is listening on — after
which nothing can connect until `systemctl --user restart monado.socket`. So configure
the unit instead of starting the service:

```sh
sudo apt install monado-service
systemctl --user set-environment SIMULATED_ENABLE=1 XRT_COMPOSITOR_FORCE_XCB=1
systemctl --user stop monado.service          # so the next client starts it with that environment
./helper/build/besiege-vr-helper --verbose --runtime /usr/share/openxr/1/openxr_monado.json
```

Name Monado's manifest even where Monado is the system's default: a user default in
`~/.config/openxr/1/active_runtime.json` (SteamVR's "Set as OpenXR runtime" writes one)
wins over `/etc/xdg`, and a running SteamVR wins when no runtime is given. Debian's
manifest, not `--runtime monado`, which finds a self-built Monado first.

`XRT_COMPOSITOR_NULL=1` instead of `XRT_COMPOSITOR_FORCE_XCB=1` runs the same with no
window. Put things back afterwards:

```sh
systemctl --user stop monado.service
systemctl --user unset-environment SIMULATED_ENABLE XRT_COMPOSITOR_FORCE_XCB XRT_COMPOSITOR_NULL
```

`--verbose` prints headset fps, game fps, requests, pose age, and capture/upload
milliseconds every 5 seconds. What good looked like (GTX 1660 Ti, 4K window, level
editor, Monado's window at 60 Hz):

```
[helper] OpenXR runtime: Monado(XRT) by Collabora et al '25.0.0+dfsg-2' 25.0.0
[helper] headset: recommended eye 896x1007
[helper] controllers drive the mouse on the panel
[helper] session running
[helper] 60 headset fps, 57 game fps, 145 requests/s, pose age 2.0 frames, grab 5.7 ms, upload 1.9 ms
```

If headset fps falls below the display's rate, the frame loop is waiting on something;
it should only ever wait on the runtime.

## 3. Menus and arrange mode

With the helper on Monado (section 2) and the game in the level editor, `--verbose`
reports `3 menus`: the top bar, the block bar and the Level Editor window. More than that
usually means an invisible menu got through (see `looksEmpty` in `backend_gl_x11.cpp`);
`vr dump` in the console lists every menu the mod found, with its rectangle.

Monado's window stays behind a fullscreen Besiege: raise it before looking, and give
Besiege focus back before pressing keys, or they go to Monado.

What was checked, and how:

- `Alt+A`, drag a menu with the mouse, `Alt+A`: its line in `~/.config/besiege-vr/panes.txt`
  changes (yaw/pitch for a view-pinned menu, position for a space-pinned one), and it has
  moved in Monado's window.
- `Alt+P` over a menu: the helper logs `<name> pinned to the view` / `to space`, and the
  menu does not jump when it switches.
- `Alt+O`: the helper logs `menus reset to their default places`.
- `grep -c NullReferenceException Player.log` stays 0 across all of it.
- Closing Besiege leaves the helper running, with nothing on show until the game is back.

Not checked: grabbing menus with a controller trigger (Monado's simulated controllers
cannot press buttons).

### The fanned bars and raised parts on Monado

How the toolbars were checked without a headset (December 2026):

- Start the helper on Monado first, then Besiege through Steam: the helper Steam starts with
  the game cannot bind the port and leaves VR to yours. A command line that contains the
  helper's name must not `pkill -f` it (it matches the shell running the command).
- The simulated headset has no controllers, so the bars, docked to the controllers by
  default, never show: give `TopBar` and `BottomBar` a space-pinned line in `panes.txt` (anchor
  0) for the test, and remove it after so the docking default applies again.
- With VR on, the title screen is laid out for VR and cannot be clicked like the flat game:
  switch VR off (`Alt+V`), enter a level, switch it on.
- Monado's window opens at 640x360 and covers whatever is under it: enlarge it and move it off
  the part of the game window you point at, or the mouse hovers Monado instead of Besiege.
- A lift of a centimetre or two does not show in a flat screenshot. A build with lift 0 shows
  whether a raised part sits exactly in the gap it rose from; a 30 cm one, that it is drawn at all.

## 4. World pointing and frame rate

Without controllers, `--test-pointer` makes the helper point into the world where the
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
[helper] 60 headset fps, 55 game fps, 134 requests/s, pose age 3.2 frames, grab 5.7 ms, upload 2.6 ms, 3 menus
```

`vr eyescale`, `vr uirate`, `vr effects` and `vr screenui` switch the costly parts at run
time for comparisons; `--no-menus` on the helper captures the eyes only.

## 5. Controllers

Add simulated controllers to the same setup:

```sh
systemctl --user set-environment SIMULATED_LEFT=simple SIMULATED_RIGHT=simple
systemctl --user stop monado.service
```

Monado's log then lists `Simple Controller (Simulated)` for both hands. They hold still,
pointing ahead; if the ray lands on the panel, Monado's window shows the cursor dot and
**the desktop pointer jumps into the panel's region of the Besiege window** — that is the
helper driving it through XTest. Start the helper with `--no-controllers` to keep your
mouse while testing anything else.

Anything drawn into the game window lands in the headset too — MangoHud's bar shows in
the left eye.

## 6. HP Reverb G2 on Monado

Debian's Monado drives the G2 once SLAM is off (how, and what does not work:
[HP-Reverb-G2-V2-on-Linux](https://github.com/anton-scholten/HP-Reverb-G2-V2-on-Linux)). With the helper on it, level editor, TITAN Xp, 4K window,
eyes 1608x1608 (window-limited):

```
[helper] 90 headset fps, 81 game fps, 143 requests/s, pose age 3.0 frames, grab 6.9 ms, upload 0.3 ms, 3 menus
```

## 7. Started by Steam, beside SteamVR

`besiege-vr-helper [options] GAME...` starts GAME and lives as long as it does; any command
stands in for the game. Its messages go to `~/.config/besiege-vr/helper.log`, or `--log`.

- `besiege-vr-helper --log /tmp/l sh -c 'sleep 3; exit 3'`: exits 3 after 3 s, the log
  says `waiting for SteamVR`. A `kill -TERM` of the helper reaches the game first.
- SteamVR detection without SteamVR: copy `sleep` to a file named `vrserver`, and give the
  helper a `HOME` holding `.local/share/Steam/steamapps/common/SteamVR/steamxr_linux64.json`
  pointing at a missing library. Running the fake `vrserver` gives `SteamVR is running`, a
  failed instance, `out of VR until SteamVR restarts`; a second run of it tries again.
- A session lost and made again in one process: Monado as in section 2, the helper with
  `--runtime /usr/share/openxr/1/openxr_monado.json sleep 30`, and
  `systemctl --user stop monado.service` mid-way. `curl -o /dev/null -w '%{http_code}'
  127.0.0.1:47811/frame` reads 200, then 503 (the mod switches VR off), then 200 once the
  helper has reconnected five seconds later. (`--runtime monado` finds a self-built Monado
  first, whose client refuses Debian's service.)

Not yet checked: through Steam's own launch option with real SteamVR, and SteamVR closing
under a live session (its instance going away is the path above, but SteamVR's own
teardown has not been watched).

## 8. In the headset: options, mods, title clicks, docking, pacing

What to look at after changing any of these; none of it can be seen without a headset.

- Title screen, OPTIONS and MODS: each opens as one whole floating window (`menus: ...
  OptionsMenu(...)` / `Mod_List(...)` in `Player.log`), not slices of it in other menus.
- Title screen, pointing at a planet or island with the controller: the hover label shows and
  the trigger loads it. Before the fix the pick stopped on `HUD Cam`'s click-catcher.
- Arrange mode (`Alt+A` or left stick click): carry a menu with the right trigger and let go
  next to the left controller. `helper.log` says `<name> docked to the left controller`; it
  hovers above that controller and follows it. Carry it off and let go: full size, in space.
  `panes.txt` keeps 2 or 3 (or 4, 5 stacked one up) in the second field across a restart.
- Handles: point at a menu outside arrange mode; a bar shows under it and a corner at its
  bottom right. Trigger on the bar carries it (let go by the other controller to dock it on top
  of what is docked there); trigger on the corner resizes it. Both bars start on the left
  controller, tools above blocks.
- Escape in a level: the pause menu opens straight ahead, and its OPTIONS can be clicked where
  the block fan overlaps it in the window. The wrench on a block: the mapper opens ahead, and
  neither bar loses a strip of itself to it.
- `panes.txt` keeps a menu's place once it has one: a line saved by an older build (e.g.
  `RETURN_TO_MENU` from before it opened in front) wins over the new default. Delete the line.
- Pacing: `vr stats` ends with `held to 90 fps (auto)` (or 45 after `game at .. fps ...: holding
  it to 45` in `Player.log`). `helper.log`'s `missed` column stays near 0;
  `vrcmd --stats` (see MODDING-NOTES) gives SteamVR's own dropped-frame count.
