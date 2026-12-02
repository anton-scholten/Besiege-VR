# Besiege VR

<img src="BesiegeVR/Resources/icon.png" alt="thumbnail" width="200" align="right">

Play [Besiege](https://store.steampowered.com/app/346010/Besiege/) in a VR headset.

Stand in the world with your machine, or shrink it onto a table in front of you and walk
around it. The game's own interface floats beside you as a screen you use with the mouse
or a controller.

Works with any headset that has an OpenXR runtime: **Steam Frame** and other SteamVR
headsets, Quest through WiVRn or ALVR, anything Monado drives.

**Needs the Besiege VR helper app running beside the game.** Besiege's mod loader does
not let a mod talk to a headset, so the mod draws the view and the helper puts it in the
headset. The helper is free and open source, in this repository.

<br clear="right">

## Install

1. Subscribe to the mod on the Steam Workshop, or from a clone:

   ```sh
   ./tools/install.sh              # symlink into Besiege_Data/Mods
   ./tools/install.sh --copy       # copy instead
   ./tools/install.sh --uninstall
   ```

2. Get the helper: from the [releases](../../releases), or build it.

   Linux:

   ```sh
   sudo apt install cmake g++ pkg-config libopenxr-dev libx11-dev libxext-dev libgl-dev
   ./tools/build-helper.sh
   ```

   Windows, cross-built from Linux (keep `openxr_loader.dll` beside the `.exe`):

   ```sh
   sudo apt install g++-mingw-w64-x86-64-posix unzip
   ./tools/build-helper-windows.sh
   ```

Set `BESIEGE_DIR` if your install isn't found automatically.

## Play

### With SteamVR: set it up once

In Steam, right-click Besiege → **Properties** → **Launch options**, and put the full path
of the helper in front of `%command%` — `./tools/build-helper.sh` prints the exact line to
paste. Steam runs the line as it is, so `/path/to/` below must become the real folder, or
Besiege will not start at all:

```
/path/to/besiege-vr-helper %command%
```

```
"C:\path\to\besiege-vr-helper.exe" %command%
```

From then on Steam starts the helper with the game. If SteamVR is running — you started
Besiege from SteamVR's library, or with SteamVR open — the game comes up in the headset;
if not, it plays flat as always, and goes into the headset as soon as SteamVR starts.
Closing SteamVR leaves the game flat again; quitting Besiege closes the helper. Enable
**Besiege VR** in the mods menu once, the first time. The helper's messages go to
`~/.config/besiege-vr/helper.log` (`%APPDATA%\besiege-vr\helper.log`).

Helper options go before `%command%` (`besiege-vr-helper --no-controllers %command%`).
With `--runtime` the helper uses that runtime whenever it answers instead of waiting
for SteamVR.

### By hand, with any runtime

1. Start your headset's runtime (SteamVR, WiVRn, Monado).
2. Run `besiege-vr-helper`. It picks SteamVR if SteamVR is running, else the system's
   OpenXR runtime; `--runtime` chooses.
3. Start Besiege, enable **Besiege VR** in the mods menu, enter a level or the sandbox.

VR switches on by itself when the helper is found, and off again — leaving the game
exactly as it was — when the helper closes. `Alt+V` turns it off and on while it runs.

On your monitor the window shows the two eyes side by side and the game's normal view
shrunk into a panel below. That is what the helper reads; leave the game **fullscreen**
and don't cover it with another window.

## Controls

| Keys | What it does |
| --- | --- |
| `Alt+V` | VR on / off |
| `Alt+R` | Recentre: where you are now becomes the middle |
| `Alt+M` | Switch between **follow** and **table** mode |
| `Alt+=` / `Alt+-` | Bigger / smaller world |
| `Alt+Q` / `Alt+E` | Turn the table 15° |

All rebindable in Besiege's controls screen.

**Follow** puts your head where the game camera is. Move the camera as usual; look
around with your head.

**Table** shrinks the world (20× by default) and sets whatever the camera is looking at
on a table in front of you. Walk round it, lean in.

## Menus

Each of Besiege's menus floats on its own: the top toolbar, the block bar, the level
editor, the block mapper, the options and mods windows, other mods' windows. Each is
**pinned in space** — it stays where you put it in the room, like a painting — or
**pinned to your view**, following your head at the angle you gave it, or **docked to a
controller**, hovering just above it as a small screen you hold. The toolbars start
pinned to your view, at the top and bottom; windows start pinned in space, where you
were looking when they opened.

To move them, enter **arrange mode**. The game ignores clicks while you do.

| Keys / controller | What it does |
| --- | --- |
| `Alt+A` / left stick click | Arrange mode on / off |
| Drag with the mouse / hold trigger on a menu | Move it |
| Carry it with the trigger and let go next to your other controller | Dock it to that controller |
| Carry a docked menu away and let go | Back in space, full size, where you left it |
| `Alt+P` over a menu / A or X on it | Switch between pinned in space and pinned to your view (a docked menu goes back in space) |
| `Alt+O` | Put every menu back where it started |

Where each menu goes is remembered between sessions (`~/.config/besiege-vr/panes.txt`,
`%APPDATA%\besiege-vr\panes.txt` on Windows).

The flat game view is hidden by default: you place and pick blocks by pointing a
controller at the world (below). To use a mouse instead, set `gameView=true` in
`settings.txt`: the flat view then floats as one more menu, and clicking on it works as
on a monitor.

## Motion controllers

Point at a menu and the helper moves the game's mouse there; it is Besiege's ordinary
interface, so everything on it works. Point anywhere else and you point into the world:
a short laser shows the ray, the block you are about to place follows it, and the
trigger places it — or picks, selects and drags, whatever a click on the world does in
the tool you have.

| Control | What it does |
| --- | --- |
| Aim at a menu | Mouse pointer on it (a dot shows where) |
| Aim at the world | The game's own mouse picking follows the controller |
| Trigger | Left click |
| Grip | Right click |
| Left stick | `W` `A` `S` `D` — move the camera |
| Right stick up / down | Scroll — zoom |
| Right A / B | `Space` (simulate) / `Escape` |
| Left X / Y | `Alt+R` (recentre) / `Alt+M` (follow / table) |

Index, Touch, Vive, WMR and simple controllers are bound; SteamVR maps others, including
the Steam Frame's, onto one of these. `--no-controllers` turns it off. For a gamepad, or to
bind your machine's keys, see [docs/STEAM-INPUT.md](docs/STEAM-INPUT.md).

## Console

Press `Ctrl+K`:

| Command | Effect |
| --- | --- |
| `vr` | Status |
| `vr on` / `vr off` | Same as `Alt+V` |
| `vr recenter` | Same as `Alt+R` |
| `vr mode follow` / `vr mode table` | Pick a mode |
| `vr scale <n>` | World units per metre in the current mode |
| `vr port <n>` | Helper port, if 47811 is taken (start the helper with `--port` too) |
| `vr dump` | List the scene's cameras, canvases and menus to the log |
| `vr stats` | Frame rate and where the time goes, since the last `vr stats` |
| `vr pick` | Log the ray the game picks with, beside the controller's |
| `vr eyescale <n>` | Eye resolution, 0.25–1 of what the window and headset allow |
| `vr reserve <n>` | Share of the window height kept for menus (sharper menus, smaller eyes) |
| `vr uirate <n>` | Redraw the menus every n frames |
| `vr framerate auto` / `full` / `half` / `off` | Hold the game to the headset's frame rate, or half of it (`auto`: half when the game can't keep up, decided again in each scene); `off` leaves the game's own cap |
| `vr effects on\|off` | Let Besiege's screen effects (blur behind panels) run while in VR |
| `vr screenui on\|off` | Let the interface also draw to the monitor (costs frame rate) |

Settings are kept in `Besiege_Data/Mods/Data/BesiegeVR_<id>/settings.txt`.

## Helper options

```
besiege-vr-helper [--port N] [--panel-distance M] [--panel-drop M] [--panel-width M]
                  [--panel-tilt DEG] [--latency-ms N] [--verbose] [--no-xr]
```

`--verbose` prints frame rates and delays every 5 seconds. `--no-xr` runs without a
headset, for checking the game side; see [docs/TESTING.md](docs/TESTING.md).

## Notes

- **Performance.** Besiege draws the world twice (two eyes) and its interface twice.
  Eyes are never bigger than your headset asks for (`supersample` in `settings.txt`
  raises that); if the game struggles, lower `eyeScale` (e.g. `vr eyescale 0.7`). On the
  monitor you see the eyes and the packed menus, not the normal game view — that is what
  the helper reads.
- **Linux and Windows.** On Linux the helper captures the game window over X11 (which
  also covers Wayland desktops, where Besiege runs under XWayland). On Windows it
  duplicates the monitor Besiege is on, so the game must be on a monitor driven by the
  GPU the headset uses, and not covered by other windows. The Windows helper is new and
  has had less testing.
- **Turn off overlays** that draw into the game (MangoHud, FPS counters): they end up in
  the left eye.
- **Comfort.** Each frame reaches the headset with the head pose it was drawn for, and
  the runtime corrects for the rest, so turning your head stays smooth even when the
  game's frame rate isn't. Moving through the world is only as smooth as the game's frame
  rate, so the mod holds the game to the headset's rate, or to exactly half of it when
  the game can't keep up (an even 45 judders less than an uneven 80 on a 90 Hz headset).
  If it still stutters, `helper.log` prints headset fps, missed frames and game fps
  every 5 seconds.

HP Reverb G2 on Linux (SteamVR, Wayland vs X11, 90 Hz, Monado, audio): [HP-Reverb-G2-V2-on-Linux](https://github.com/anton-scholten/HP-Reverb-G2-V2-on-Linux).

How the two halves fit together: [docs/PROTOCOL.md](docs/PROTOCOL.md).

AI agent? see [AGENTS.md](AGENTS.md) for layout, build, and any relevant info.
[docs/MODDING-NOTES.md](docs/MODDING-NOTES.md) has what this mod learned about Besiege.

## Licence

GPL-3.0. Besiege is Spiderling Studios'; nothing of theirs is redistributed here.
