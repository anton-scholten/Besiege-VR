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

![The title screen in VR: the planet with its worlds circling it, the logo above and each controller's buttons beside it](Promo_1.jpg)

## Install

Download the [latest release](https://github.com/anton-scholten/Besiege-VR/releases/latest).

### Linux

1. Extract `besiege-vr-linux-x86_64.tar.gz` into Besiege's folder (Steam → right-click Besiege →
   **Manage** → **Browse local files**):
   ```sh
   tar -xzf besiege-vr-linux-x86_64.tar.gz -C "/path/to/Besiege"
   ```
2. Steam → right-click Besiege → **Properties** → **Launch options**:
   ```
   "/path/to/Besiege/run_besiegevr.sh" %command%
   ```

Uninstall: clear the launch option, delete `BesiegeVR/`, `run_besiegevr.sh`, `libdoorstop.so` and
`libbesiegevr.so`, `libopenxr_loader.so.1`, `libjsoncpp.so.26` in `Besiege_Data/Plugins/x86_64/`.

### Windows (untested)

1. Extract `besiege-vr-windows-x64.zip` into Besiege's folder.
2. Launch options: `-force-glcore` (without it Besiege draws with Direct3D and stays flat).
3. SteamVR → **Settings** → **OpenXR** → **Set SteamVR as OpenXR runtime**.

Uninstall: clear the launch option and delete `BesiegeVR\`, `winhttp.dll`, `doorstop_config.ini`,
`openxr_loader.dll` and `Besiege_Data\Plugins\besiegevr.dll`.

Under Proton, use the Linux build: Proton's OpenXR cannot run the Windows build's OpenGL session.

Later versions install themselves: the mod offers them on the title screen.

### From source

Linux, with Besiege installed through Steam (the build uses its C# compiler):

```sh
git clone https://github.com/anton-scholten/Besiege-VR && cd Besiege-VR
sudo apt install cmake g++ pkg-config libopenxr-dev libopenxr-loader1 libjsoncpp26 libx11-dev libgl-dev libxtst6
./tools/install.sh --copy
```

`install.sh` finds Besiege through Steam's libraries (else set `BESIEGE_DIR`) and prints the launch
option. `./tools/install.sh --uninstall` removes it. The Windows files: `sudo apt install mingw-w64 zip`,
then `./tools/package-windows.sh`.

## Play

Start SteamVR and Besiege, in either order: the game is in the headset while SteamVR runs and flat
when it does not. `Alt+V` switches VR on and off. For Monado or WiVRn, put `BESIEGEVR_RUNTIME=monado`
(or a runtime's manifest path) in front of the launch option.

| Keybind | Left controller | Right controller |
| --- | --- | --- |
| Aim | Ray that carries menus by their handles | The mouse pointer, on a menu or in the world |
| Trigger | Carry menus by their bars | Click. In the world: select, hold and sweep for a box. Simulating: the VR god tool |
| Grip | Time scale: hold and turn the wrist (0-200 %) | Right click on a menu; in the world, delete |
| A / X | X: flip or reverse the hovered block | A: start / stop the simulation |
| B / Y | Y held: the right stick sizes the world (sideways) and zooms (up and down) | B: rotate the block you are about to place |
| Stick | Walk where you look | Sideways: turn. Up and down: rise and sink; on a menu, scroll |
| Stick click | - | Follow what you point at. Hold 1.5 s: recenter |
| Menu button | Pause, close, back | Show or hide the VR keyboard |

![Building in the desert: the toolbars fanned over the left controller, a block's card raised from the block bar, and each controller's buttons beside it](Promo_2.jpg)

**Left-handed controls** in the VR MOD options tab swap the hands. SteamVR's binding screen moves any
of these to other buttons. On Index, B is the menu button and nothing rotates. A panel beside each
controller shows what its buttons do right now. While the machine runs, any controller input can be
one of its keys.

![The world's size dial over an army of knights, shown while the left Y is held](Promo_6.jpg)

## Menus

Every menu floats on its own. Use the handles under it: the **bar** carries it, the **corner** sizes
it, the **dot** pins it to your view. Let a menu go next to your other controller to dock it there. The
toolbars are fans docked on your left controller, with the time scale and the level's progress as arcs
under the tools.

Important windows (pause, options, mods, loading and saving, level settings) open straight ahead,
alone, and darken the world. Lists scroll by dragging. Hold the trigger on a number box and drag
sideways to step its value along a ruler. The VR keyboard types into any text box and the chat.

![The level editor's window beside the fanned toolbars, the hovered house turning as a 3D model](Promo_3.jpg)

While your machine runs, its keys are a menu of key caps: point and hold the trigger to hold a key. In
the key mapper any controller input can be mapped as a machine key; sticks, triggers and grips are
analogue.

![A machine's keys as a menu of key caps while it runs, one held with the trigger](Promo_7.jpg)

## God tools

Four "VR GOD" buttons in Besiege's settings fold-out, one at a time:

| Tool | What it does |
| --- | --- |
| Swords | A giant stone sword in each hand |
| Wind | Hold the trigger: wind blows along your ray |
| Meteor | Each pull drops a burning rock where you point |
| Sun ray | Hold the trigger: a beam of sunlight sets on fire what you point at |

![Meteors falling on a village, picked in the VR GOD buttons of the settings fold-out](Promo_4.jpg)

![The sun ray setting a house and crates on fire](Promo_5.jpg)

## Settings

The **VR MOD** tab in Besiege's options: menu opacity and blur, render resolution and frame rate, 3D
previews, drawn controllers, binding panels, analogue machine keys, toolbar arc radius, left-handed
controls, update checks, and "Menu window positions", which puts every menu back. Saved in
`~/.config/besiege-vr/settings.txt` (Windows: `%APPDATA%\besiege-vr\`); keys in `keys.txt` beside it.

At start the mod looks for a newer release on GitHub and offers it on the title screen.

## Troubleshooting

In the game, open the console (`Ctrl+K`) and type `vr report`: it writes `report.txt` in the settings
folder, with every log of this run and the one before. Attach it to an
[issue](https://github.com/anton-scholten/Besiege-VR/issues).

- No `loader.log` in that folder: the mod never started; check the launch option.
- A crash opening a level: the game was not started through `run_besiegevr.sh`.
- Slow: lower the render resolution in the VR MOD tab, or `vr eyescale 0.7`.
- Overlays such as MangoHud show up in the left eye.
- HP Reverb G2 on Linux: [HP-Reverb-G2-V2-on-Linux](https://github.com/anton-scholten/HP-Reverb-G2-V2-on-Linux).

## Testing without a headset

Linux, with Monado installed (`monado-service`) and no SteamVR needed. From the repository folder,
with the mod installed (`tools/install.sh`):

```bash
QWERTY=1 BESIEGEVR_TEST_MODEL=1 BESIEGEVR_TEST_BOUND=hp tools/testgame.sh start title
```

`title` can be `editor` (the level editor) or `scene <name>`. The window "Monado" shows the headset's
view, both eyes, menus included. Click into the small window "Monado! ✨⚡🔥" under the game and keep it
focused (do not close it): W A S D Q E walk, dragging with the right mouse button turns, and holding
left Ctrl (left controller) or left Alt (right controller) moves a controller with the same keys and
turns it with the right-button drag. A left click in that window is the right controller's trigger: it
clicks Besiege where the ray points. The G2's controller models need one run on SteamVR first, which
saves them.

Contributors: start with [AGENTS.md](AGENTS.md). [docs/](docs/) has the protocol, testing and modding
notes.

## Licence

GPL-3.0. Besiege is Spiderling Studios'; nothing of theirs is redistributed here.
