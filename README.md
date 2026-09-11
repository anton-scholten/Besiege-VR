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

1. Start your headset's runtime (SteamVR, WiVRn, Monado).
2. Run `besiege-vr-helper`.
3. Start Besiege, enable **Besiege VR** in the mods menu, enter a level or the sandbox.

VR switches on by itself when the helper is found, and off again — leaving the game
exactly as it was — when the helper closes.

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
editor, the block mapper, other mods' windows. Each is either **pinned in space** — it
stays where you put it in the room — or **pinned to your view**, following your head
at the angle you gave it. The toolbars start pinned to your view, at the top and
bottom; windows start pinned in space, where you were looking when they opened.

To move them, enter **arrange mode**. The game ignores clicks while you do.

| Keys / controller | What it does |
| --- | --- |
| `Alt+A` / left stick click | Arrange mode on / off |
| Drag with the mouse / hold trigger on a menu | Move it |
| `Alt+P` over a menu / A or X on it | Switch between pinned in space and pinned to your view |
| `Alt+O` | Put every menu back where it started |

Where each menu goes is remembered between sessions (`~/.config/besiege-vr/panes.txt`,
`%APPDATA%\besiege-vr\panes.txt` on Windows).

The flat game view is hidden by default, so clicking on the world itself — placing and
picking blocks — has nowhere to happen yet. Until you can point at the world directly,
set `gameView=true` in `settings.txt`: the flat view then floats as one more menu, and
clicking on it works as on a monitor.

## Motion controllers

Point at the floating panel and the helper moves the game's mouse there; it is Besiege's
ordinary interface, so everything on it works.

| Control | What it does |
| --- | --- |
| Aim at the panel | Mouse pointer (a dot shows where) |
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
| `vr dump` | List the scene's cameras and canvases to the log |

Settings are kept in `Besiege_Data/Mods/Data/BesiegeVR_<id>/settings.txt`.

## Helper options

```
besiege-vr-helper [--port N] [--panel-distance M] [--panel-drop M] [--panel-width M]
                  [--panel-tilt DEG] [--latency-ms N] [--verbose] [--no-xr]
```

`--verbose` prints frame rates and delays every 5 seconds. `--no-xr` runs without a
headset, for checking the game side; see [docs/TESTING.md](docs/TESTING.md).

## Notes

- **Performance.** Besiege draws the world three times (two eyes and the panel). If
  it struggles, lower `eyeScale` in `settings.txt` (e.g. `0.7`).
- **Linux and Windows.** On Linux the helper captures the game window over X11 (which
  also covers Wayland desktops, where Besiege runs under XWayland). On Windows it
  duplicates the monitor Besiege is on, so the game must be on a monitor driven by the
  GPU the headset uses, and not covered by other windows. The Windows helper is new and
  has had less testing.
- **Turn off overlays** that draw into the game (MangoHud, FPS counters): they end up in
  the left eye.
- **Comfort.** Each frame reaches the headset with the head pose it was drawn for, and
  the runtime corrects for the rest, so turning your head stays smooth even when the
  game's frame rate isn't.

How the two halves fit together: [docs/PROTOCOL.md](docs/PROTOCOL.md).

AI agent? see [AGENTS.md](AGENTS.md) for layout, build, and any relevant info.
[docs/MODDING-NOTES.md](docs/MODDING-NOTES.md) has what this mod learned about Besiege.

## Licence

GPL-3.0. Besiege is Spiderling Studios'; nothing of theirs is redistributed here.
