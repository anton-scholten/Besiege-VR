# Besiege VR

<img src="BesiegeVR/Resources/icon.png" alt="thumbnail" width="160" align="right">

Play [Besiege](https://store.steampowered.com/app/346010/Besiege/) in a VR headset: stand
in the world beside your machine, or shrink it onto a table in front of you. Besiege's
menus float around you and work with a controller or the mouse.

Two parts, both from this repository:

- **the mod**, which Besiege loads, draws both eyes into the game window;
- **the helper**, a small program run beside the game, puts them in the headset. Besiege
  does not let a mod talk to a headset itself.

Works with any OpenXR runtime: SteamVR, Monado, WiVRn. Tested on Linux with an HP Reverb
G2 on SteamVR; the Windows helper has had little testing.

<br clear="right">

## Install

There are no prebuilt downloads yet; get this repository (`git clone` or **Code →
Download ZIP**).

### Linux

```sh
sudo apt install cmake g++ pkg-config libopenxr-dev libx11-dev libxext-dev libgl-dev libxtst6
./tools/install.sh --copy        # the mod and its loader, into the Besiege folder
./tools/build-helper.sh          # the helper; prints the Steam launch option to use
```

Set `BESIEGE_DIR=/path/to/Besiege` if the game is not found. The mod does not go through
Besiege's Mods menu any more: `install.sh` puts `BesiegeVR/`, `run_besiegevr.sh` and
`libdoorstop.so` (UnityDoorstop) in the game folder, and removes an older
`Besiege_Data/Mods/BesiegeVR`. `./tools/install.sh --uninstall` takes them out again.

### Windows

**The mod does not start on Windows yet.** It now starts through UnityDoorstop instead of
Besiege's mod loader, and doorstop's Windows half (`winhttp.dll`) is not in this
repository yet. What follows is the helper alone.

1. **The helper:** build it on Linux or in WSL (Ubuntu):
   ```sh
   sudo apt install g++-mingw-w64-x86-64-posix unzip
   ./tools/build-helper-windows.sh
   ```
   Copy `helper/build-windows/besiege-vr-helper.exe` and `openxr_loader.dll` to one folder on
   Windows; the `.dll` must stay beside the `.exe`. The Steam launch option below has not
   been tried on Windows yet.

## Play

**Set up once:** in Steam, right-click Besiege → **Properties** → **Launch options**, and
put the helper's full path in front of `%command%`:

```
/home/you/Besiege-VR/helper/build/besiege-vr-helper %command%
```
```
"C:\Games\BesiegeVR\besiege-vr-helper.exe" %command%
```

The helper starts the game through `run_besiegevr.sh`, which starts Besiege VR with it.

**Every time:** start SteamVR, then Besiege. The game opens in the headset; without
SteamVR it plays flat, and switches to the headset when SteamVR starts. Quitting Besiege
closes the helper.

**Other runtimes (Monado, WiVRn):** start the runtime, run `besiege-vr-helper` yourself,
then start Besiege. VR switches on when the mod finds the helper, and off when it closes.

Keep Besiege **fullscreen** and uncovered: the helper reads the picture from its window.

## Controls

| Keys | Controller | What it does |
| --- | --- | --- |
| | Aim at a menu / the world | Mouse pointer on that menu / the game picks along the ray |
| | Trigger / grip | Left / right click |
| | Left stick / right stick | Walk where you look / zoom |
| | Right A / B | `Space` (simulate) / `Escape` |
| `Alt+V` | | VR on / off |
| `Alt+R` | Left X | Recentre |
| `Alt+M` | Left Y | **Follow** (you stand at the game camera) / **table** (the world shrunk in front of you) |
| `Alt+=` / `Alt+-` | | Bigger / smaller world |
| `Alt+Q` / `Alt+E` | | Turn the table 15° |

Keys are rebound in `~/.config/besiege-vr/keys.txt` (`%APPDATA%\besiege-vr\keys.txt` on Windows): `vr-toggle=LeftAlt+V`, Unity key names; `vr keys` in the console reloads it. Gamepads and other bindings:
[docs/STEAM-INPUT.md](docs/STEAM-INPUT.md).

### Menus

Each menu floats on its own: **pinned in space** (stays put in the room), **pinned to your
view** (follows your head) or **docked to a controller** (hovers above it, several stacked
one above another). Point at a menu and two handles show under it, as in SteamVR's own
windows (always shown, in the toolbars' dark grey): hold the trigger on the **bar** below it to carry it (it turns to face back along your controller's ray, so you can hang one above your head; let go next to your other
controller to dock it there, anywhere else to leave it in the room; while it is close enough a
light outline shows where it will go), on the bottom right **corner** to make it bigger or
smaller. The pause menu, options, the level editor and the block mapper open straight in front
of you. Besiege's own dragging of windows (the level editor by its header) is off in VR: use the
handles. Arrange mode, where the game ignores clicks, does the same and more:

| Keys | Controller | What it does |
| --- | --- | --- |
| `Alt+A` | Left stick click | Arrange mode on / off |
| Mouse drag | Hold trigger on a menu | Move it |
| | Let go next to your other controller | Dock it there; carry it off again to undock |
| `Alt+P` | A or X on a menu | Pinned in space ↔ pinned to your view |
| `Alt+O` | | Every menu back to its starting place |
| | Trigger on a toolbar's amber bar | Move that toolbar (let go next to a controller to dock it) |
| | Hold the bar, thumbstick up/down / left/right | Fan wider or narrower / buttons bigger or smaller |
| | A or X on the bar | Toolbar as a fan ↔ flat rows |

The toolbars are laid out as fans in the game itself, on screen as in the headset: both stand
on your left controller, the tools above the blocks (`Alt+O` puts them back there). Dock one
on the other controller to split them.
`vr fan off` brings back Besiege's flat bars.

## If something is wrong

- **Helper messages:** `~/.config/besiege-vr/helper.log` (Windows: `%APPDATA%\besiege-vr\helper.log`).
  Every 5 s it logs headset fps, missed frames and game fps.
- **Game console** (`Ctrl+K`): `vr` shows status; `vr eyescale 0.7` lowers eye resolution if
  the game is slow; `vr framerate full|half|auto` sets how the game is paced (default `auto`
  drops to half the headset's rate when the game can't keep up).
- **Overlays** that draw into the game (MangoHud, FPS counters) show up in the left eye: turn
  them off.
- **Helper options:** `besiege-vr-helper --help`.
- **HP Reverb G2 on Linux** (Wayland vs X11, 90 Hz, OpenXR default runtime):
  [HP-Reverb-G2-V2-on-Linux](https://github.com/anton-scholten/HP-Reverb-G2-V2-on-Linux).

Developers: [AGENTS.md](AGENTS.md), [docs/](docs/).

## Licence

GPL-3.0. Besiege belongs to Spiderling Studios; nothing of theirs is redistributed here.
