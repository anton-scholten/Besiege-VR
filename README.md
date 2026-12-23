# Besiege VR

<img src="BesiegeVR/Resources/icon.png" alt="Besiege VR mod logo" width="160" align="right">

Besiege VR mod: play the PC version of [Besiege](https://store.steampowered.com/app/346010/Besiege/) in a VR headset, with motion controllers!

This mod cannot be on the Steam Workshop since Besiege's mod loader is too restrictive: we need to start the game using a script (UnityDoorstop) and connect to the headset through OpenXR.

This mod was built and tested on Linux (through SteamVR and an HP Reverb G2).
A Windows build is available but needs to be tested.

<br clear="right">

![Besiege's title screen in VR: the main planet is in the center with the different worlds circling it. The logo is above the planet and the controllers are shown on the bottom of the screen with their buttons bindings listed alongside them.](Promo_1.jpg)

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
   ./run_besiegevr.sh %command%
   ```

Note: use the Linux build of the game (that should already be the case): Proton's OpenXR cannot run the Windows build's OpenGL session.

Uninstall: clear the launch option, delete `BesiegeVR/`, `run_besiegevr.sh`, `libdoorstop.so` and `libbesiegevr.so`, `libopenxr_loader.so.1`, `libjsoncpp.so.26` in `Besiege_Data/Plugins/x86_64/`.

### Windows (untested)

1. Extract `besiege-vr-windows-x64.zip` into Besiege's folder.
2. Launch options: `-force-glcore` (without it Besiege draws with Direct3D and stays flat).
3. SteamVR → **Settings** → **OpenXR** → **Set SteamVR as OpenXR runtime**.

Uninstall: clear the launch option and delete `BesiegeVR\`, `winhttp.dll`, `doorstop_config.ini`, `openxr_loader.dll` and `Besiege_Data\Plugins\besiegevr.dll`.

An auto-updater is built in so future updates should give you a prompt on the title screen to install it directly from within the game.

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

Start SteamVR and Besiege (shouldn't matter which one is started first).
The game runs in the headset while SteamVR is active, otherwise Besiege will show in the usual flat screen when SteamVR is off.
`Alt+V` switches VR on and off.
For Monado or WiVRn, put `BESIEGEVR_RUNTIME=monado` (or a runtime's manifest path) in front of the launch option.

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

Left-handed controls can be enabled in the VR MOD options tab.
Access it by opening the same option menu as regular Besiege, there is just a new tab.

You can rebind controls through SteamVR's binding screen.
For example, on the Index, B is the menu button and does not make blocks rotate before placing them.

By default, a help panel is shown besides each controller so you know what the buttons do.
For simulation, you can either map a controller's input to any block, use the menu that shows up with the keybinds of the machine, or use your keyboard to press the keys.

![The world's size dial over an army of knights, shown while the left Y is held](Promo_6.jpg)

## Menus and interaction

Every menu can be made to float next to you, dock to either controllers, or pinned in space to stay where it is while you walk away.
To do so, use the flat horizontal **bar** handle under the menu.
Use the **dot** to pin the menu in space, and rescale the menu with the **corner**.
To dock to a controller, just move the menu using the **bar** onto a controller and you should see a white outline above the controller telling you the menu will dock there.

Important windows (pause, options, mods, loading and saving, level settings) open in front of you by themselves and darken the world.

Lists scroll by click and drag.
If there is a number box input (for example the translate and rotate amount), you can click and hold the trigger on the number box and drag sideways to increase/decrease the value.

For precise inputs, a VR keyboard is availabe to type into any text box or the multiplayer chat.

![The level editor's window beside the fanned toolbars, the hovered house turning as a 3D model](Promo_3.jpg)


During simulation, the keybindings of your machine are shown on a menu.

![A machine's keys as a menu of key caps while it runs, one held with the trigger](Promo_7.jpg)

## God tools
| Tool | Description |
| --- | --- |
| Swords | A giant stone sword in each hand |
| Wind | Hold the trigger to blow some air |
| Meteor | Pull the trigger to drop a meteor from the sky |
| Sun ray | Hold the trigger and a beam of light from the sky will set things on fire |

![Meteors falling on a village, picked in the VR GOD buttons of the settings fold-out](Promo_4.jpg)

![The sun ray setting a house and crates on fire](Promo_5.jpg)

## Settings

This mod adds a few options to Besiege's options menu under its **VR MOD** tab: menu opacity and blur, render resolution and frame rate, 3D previews, drawn controllers, binding panels, analogue machine keys, controller vibration, toolbar arc radius, left-handed
controls, update checks, and "Menu window positions".
The position and scale of the menus you move around are saved in
`~/.config/besiege-vr/settings.txt` (on Windows: `%APPDATA%\besiege-vr\`); keys in `keys.txt` beside it.

At start the mod looks for a newer release on GitHub and offers it on the title screen.

## Troubleshooting

In the game, open the console (`Ctrl+K`) and type `vr report`: it writes `report.txt` in the settings folder, with every log of this run and the one before. Attach it to an [issue](https://github.com/anton-scholten/Besiege-VR/issues).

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
