# Besiege VR

<img src="BesiegeVR/Resources/icon.png" alt="thumbnail" width="160" align="right">

Play [Besiege](https://store.steampowered.com/app/346010/Besiege/) in a VR headset: stand
in the world beside your machine, with Besiege's menus floating around you, worked by the
controllers.

It is not a Workshop mod. Besiege's mod loader does not let a mod talk to a headset, so this
starts with the game through a small launch script (UnityDoorstop) and reaches the headset
through OpenXR from inside the game.

Linux; a Windows build exists but is untested. Tested with an HP Reverb G2 on SteamVR, and with Monado.

<br clear="right">

## Install

No prebuilt downloads yet: build from this repository.

### Linux

1. Get the code and the build tools (Debian/Ubuntu package names):
   ```sh
   git clone https://github.com/anton-scholten/Besiege-VR && cd Besiege-VR
   sudo apt install cmake g++ pkg-config libopenxr-dev libopenxr-loader1 libjsoncpp26 libx11-dev libgl-dev libxtst6
   ```
2. Build and copy into Besiege's folder (found by itself; else set `BESIEGE_DIR=/path/to/Besiege`):
   ```sh
   ./tools/install.sh --copy
   ```
3. Steam → right-click Besiege → **Properties** → **Launch options**: the line `install.sh` printed,
   ```
   "/path/to/Besiege/run_besiegevr.sh" %command%
   ```

Uninstall: `./tools/install.sh --uninstall` and clear the launch option.

### Windows (untested)

1. On Linux, with the code above: `sudo apt install mingw-w64 zip`, then `./tools/package-windows.sh`.
2. Extract `dist/besiege-vr-windows-x64.zip` into Besiege's folder (Steam → **Manage** → **Browse local files**).
3. Launch options: `-force-glcore`.
4. SteamVR → **Settings** → **OpenXR** → **Set SteamVR as OpenXR runtime**.

Under Proton, use the Linux build: Proton's OpenXR cannot run the Windows build's OpenGL session.

## Troubleshooting

Logs and settings are in `~/.config/besiege-vr/` (Windows: `%APPDATA%\besiege-vr\`). In the game,
open the console (`Ctrl+K`) and type `vr report`: it writes `report.txt` there, with every log of this
run and the one before. Attach that file to an [issue](https://github.com/anton-scholten/Besiege-VR/issues).
No `loader.log` in that folder means the mod never started: check the launch option.

## Play

Start SteamVR and Besiege, in either order. The game is in the headset while SteamVR runs and
flat when it does not; `Alt+V` switches VR on and off. For Monado or WiVRn, put
`BESIEGEVR_RUNTIME=monado` (or a runtime's manifest path) in front of the launch option.

| Controller | What it does |
| --- | --- |
| Right controller, aimed | The mouse pointer, on a menu or in the world |
| Right trigger | Click. Held and swept in the world: box selection |
| Right grip | Right click on a menu; in the world, delete what you point at |
| A | Start / stop the simulation |
| B | Rotate the block you are about to place |
| Menu button | `Escape`: close, back, pause |
| Left stick | Walk where you look |
| Right stick | Turn round the camera's target; up and down to rise and sink |
| Right stick click | Centre the camera on what you point at. Hold 1.5 s to recenter |
| Left grip, wrist turned | Time scale knob, 0 to 200 % |
| Left Y held + right stick | Sideways: the world's size. Up and down: zoom |

**Left-handed controls** in the VR MOD options tab swap the two hands. SteamVR's binding screen
moves any of these to other buttons. On Index, B closes and nothing rotates.

## Menus

Every menu floats on its own. Use the handles under it: the **bar** carries it, the **corner**
sizes it, and the **dot** pins it to your view. Let a menu go next to your other controller to dock
it there. The toolbars are fans docked on your left controller, the tools above the blocks. Under
the tools are two arcs, the time scale and the level's progress.

Important windows open straight ahead, alone, and darken the world until you close them: the
pause menu, options, mods, loading and saving, and level settings. Lists scroll by dragging in
them. Hold the trigger on a number box and drag it sideways to step its value along a ruler.

While your machine runs, its keys show as a menu of Besiege's key caps: point and hold the trigger
to hold that key. In the key mapper, any controller input (trigger, grip, face button, stick
direction) can be mapped as a machine key.

Point at a block for a turning 3D preview of it. The title screen stands around you in 3D: the
right stick spins the planet.

## God tools

Four "VR GOD" buttons in Besiege's settings fold-out, one at a time:

| Tool | What it does |
| --- | --- |
| Swords | A giant stone sword in each hand |
| Wind | Hold the trigger: wind blows along your ray, its twirls and dust going out at the wind's speed |
| Meteor | Each pull drops a burning rock where you point |
| Sun ray | Hold the trigger: a beam of sunlight sets on fire whatever you point at |

## Settings

The **VR MOD** tab in Besiege's options holds:
- menu opacity and blur;
- render resolution and frame rate;
- 3D previews and drawn controllers;
- toolbar arc radius;
- left-handed controls;
- update checks;
- "Menu window positions", which puts every menu back.

All are saved in `~/.config/besiege-vr/settings.txt`. Keys are in `keys.txt` beside it.

At start the mod looks for a newer release on GitHub and offers it on the title screen. Links
the game opens go to your desktop browser.

## Notes

- Logs: `~/.config/besiege-vr/vr.log` and `loader.log`; the mod's own messages are in
  `Player.log` and the console (`Ctrl+K`, `vr` for status).
- Slow? Lower the render resolution in the VR MOD tab, or `vr eyescale 0.7`.
- Overlays such as MangoHud show up in the left eye.
- A crash opening a level usually means the game was not started through `run_besiegevr.sh`.
- HP Reverb G2 on Linux: [HP-Reverb-G2-V2-on-Linux](https://github.com/anton-scholten/HP-Reverb-G2-V2-on-Linux).

Contributors: start with [AGENTS.md](AGENTS.md) for layout, build, and the rules of the code.
[docs/](docs/) has the protocol, testing and modding notes.

## Licence

GPL-3.0. Besiege is Spiderling Studios'; nothing of theirs is redistributed here.
