# Besiege VR

<img src="BesiegeVR/Resources/icon.png" alt="thumbnail" width="160" align="right">

Play [Besiege](https://store.steampowered.com/app/346010/Besiege/) in a VR headset: stand
in the world beside your machine, or shrink it onto a table in front of you. Besiege's
menus float around you and work with a controller or the mouse.

It is not a Workshop mod: Besiege's mod loader does not let a mod talk to a headset. It
starts with the game through a small launcher script (UnityDoorstop) and puts the game in the
headset through OpenXR, from inside the game.

Linux only, so far. Tested with an HP Reverb G2 on SteamVR, and with Monado.

<br clear="right">

## Install

There are no prebuilt downloads yet; get this repository (`git clone` or **Code →
Download ZIP**) and build it:

```sh
sudo apt install cmake g++ pkg-config libopenxr-dev libopenxr-loader1 libjsoncpp26 libx11-dev libgl-dev libxtst6
./tools/install.sh --copy
```

That compiles the mod with Besiege's own compiler and the OpenXR side with CMake, and puts
into the Besiege folder: `BesiegeVR/`, `run_besiegevr.sh` and `libdoorstop.so`, and
`libbesiegevr.so` with the two libraries it needs in `Besiege_Data/Plugins/x86_64/`. Set
`BESIEGE_DIR=/path/to/Besiege` if the game is not found. It also removes an older
`Besiege_Data/Mods/BesiegeVR`, from when this was a Workshop mod (both would start).
`./tools/install.sh --uninstall` takes it all out again.

**Windows:** not yet. The OpenXR side is Linux (OpenGL, X11) and doorstop's Windows half is
not in this repository.

## Play

**Set up once:** in Steam, right-click Besiege → **Properties** → **Launch options**:

```
"/path/to/Besiege/run_besiegevr.sh" %command%
```

(`install.sh` prints the line with your path.) Started without it, Besiege is the plain game.

**Every time:** start SteamVR and Besiege, in either order. The game is in the headset
whenever SteamVR runs and plays flat when it does not. Quitting VR from SteamVR's dashboard
leaves the game flat until SteamVR restarts.

**Other runtimes (Monado, WiVRn):** put the runtime in front of the launch option,
`BESIEGEVR_RUNTIME=monado "/path/to/Besiege/run_besiegevr.sh" %command%`, or a runtime's
manifest path instead of `monado`. VR then starts whenever that runtime has a headset.

## Controls

| Keys | Controller | What it does |
| --- | --- | --- |
| | Aim at a menu / the world | Mouse pointer on that menu / the game picks along the ray |
| | Trigger / grip | Left / right click |
| | Right grip, pointing into the world | `Delete`: removes the block or level object pointed at (held: keeps deleting) |
| | Left grip, held off any menu, and turn the wrist | Time knob: turn clockwise for faster, anticlockwise for slower, half a turn from 0 to 200 %; a dial in front of you, a little low, shows the time scale, catching at every 25 % |
| | Left stick | Walk where you look |
| | Right stick up/down / left/right | Move yourself up / down; orbit the camera round what it looks at (push left, the view turns left). Up/down scrolls a menu the ray is on |
| | Right stick click | Middle click: centre the camera on what you point at (and undo your walking and rising) |
| `F1` | Left stick click | Reset the camera, as Besiege's `F1` (and undo your walking and rising) |
| | Right A / B | `Space` (simulate) / `Escape` |
| `Alt+V` | | VR on / off |
| `Alt+R` | Left X | Recentre |
| `Alt+M` | Left Y | **Follow** (you stand at the game camera) / **table** (the world shrunk in front of you) |
| `Alt+=` / `Alt+-` | | Bigger / smaller world |
| `Alt+Q` / `Alt+E` | | Turn the table 15° |

The controller buttons are named for Index, Quest (Touch), WMR, HP Reverb G2, Vive, Vive Cosmos
and Focus 3, Pico 4 and Quest Pro controllers; SteamVR fits other controllers to one of those, and
its controller binding screen (for Besiege)
changes any of them. A Vive wand has no A, B, X or Y: give recentre, follow and simulate a button
there.

Winning a level brings the win screen up in front of you, fixed to your view, with confetti
falling all round.

Keys are rebound in `~/.config/besiege-vr/keys.txt`: `vr-toggle=LeftAlt+V`, Unity key names; `vr keys` in the console reloads it. Gamepads and other bindings:
[docs/STEAM-INPUT.md](docs/STEAM-INPUT.md).

### Menus

Each menu floats on its own: **pinned in space** (stays put in the room), **pinned to your
view** (follows your head) or **docked to a controller** (hovers above it, several stacked
one above another). Point at a menu and two handles show under it, as in SteamVR's own
windows (always shown, in Besiege's dark see-through, red while you point at one): hold the trigger on the **bar** below it to carry it (it turns to face back along your controller's ray, so you can hang one above your head; let go next to your other
controller to dock it there, anywhere else to leave it in the room; while it is close enough a
light outline shows where it will go), on the bottom right **corner** to make it bigger or
smaller. The pause menu, options, the level editor and the block mapper open straight in front
of you. Windows that only open one at a time (the title's options, mods and achievements, the
Home menu, the options from the settings panel's `...`, the credits) have no handles: they open
in front of you at one size, and the Home menu, options, mods, achievements, level settings and
loading and saving darken the world behind them and take the controllers until they close (on the
title the planets move back behind them). Lists such as the mod list scroll by dragging in them. Besiege's own dragging of windows (the level editor by its header) is off in VR: use the
handles. Arrange mode, where the game ignores clicks, does the same and more:

| Keys | Controller | What it does |
| --- | --- | --- |
| `Alt+A` | Hold the left stick down (0.6 s); any press leaves | Arrange mode on / off |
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
They are always fanned in VR (`vr fan off` in the console brings back Besiege's flat bars
until the game restarts).

Under the tools are two arcs: the time scale, whose white knob you drag along it (it catches at
every 25 % from 0 to 200 %, and follows the automatic time scale when that is on), and below it
the level's progress, filling clockwise as Besiege's own progress bar does. Levels without a
progress bar leave that arc's place empty.

Point at a block, or at an object in the level editor's list, and it turns in front of its
button as a 3D model, in the skin picked for it. Click a selected block again for its skins: they
open above it, and a skin's name shows in front of the panel as you point at it. The info button's
panel (block count, keys, centre of mass) hangs straight under it, and its toggles' tips, like those
of free build and allow intersection, show beside them. Other players' name labels turn to face you,
upright. `preview3d false` in `~/.config/besiege-vr/settings.txt` switches that
off.

The title screen stands around you in 3D. In `settings.txt`: `titleDistance` and `titleSize`
(metres away and high), `titleLower` (how far below eye level) and `titleOrbitCloser` (how
much nearer the moons and worlds orbiting the planet come).

**Options:** Besiege's options window has a **VR MOD** tab, right of Controls: how see-through
the menus' backgrounds are (0: none behind the buttons, 100: opaque), whether the world behind
them is blurred, the render resolution (lower it, from 100 % of what the headset asks for, if
the frame rate is low), the frame rate, 3D block previews, drawn controllers, and whether to
check for updates. They are saved in `~/.config/besiege-vr/settings.txt`.

**Important windows** (the Home menu, the big options window, "destroy your machine?", "delete
the level?", loading and saving, the achievements) open straight ahead, twice as large, alone: the
other menus are hidden and the world darkened until you close them.

**Behind a menu** you see its back: its dark background in its shape, without icons or text, not the menu mirrored. The title's logo
and buttons read the right way round from behind too.

**Move, rotate and scale handles** (the level editor's and the machine tools') are sized for
your eyes, not the game camera, and drawn whole; `gizmoScale` in `settings.txt` sets how big.
When the game opens a link (the Discord button, the mod's credit line), a small window says so:
the page is in your browser on the desktop.

**The title screen:** the right stick spins the planet, and the worlds round it turn with it;
they also circle it slowly by themselves. Point at a continent or planet and what it is stands
under the Besiege logo. The expansions' two worlds and the multiverse stand near you on the left,
as the sandboxes' statue does on the right; they and the multiverse's black hole are clicked
anywhere on what you see of them. Without the expansions the others circle all the same. Turn
round: a black sheep floats behind you.

**A world's islands** (click a continent on the title's planet) are seen level from above; turn
round them with the right stick and walk over them with the left; the sea runs to the horizon. A level is picked anywhere
on its island, the top of its rock pillar and what stands on it. Their name stands just above the horizon with the back arrow beside
it, and the level you point at (its island, the top of its rock pillar and what stands on it)
is described under it.

**Game resolution:** a resolution lower than your screen in Besiege's options works in VR; the
controllers still point at the right place.

**Updates:** at start the mod looks for a newer release on GitHub. If there is one, a window on
the title screen offers it: **Update** installs it (the game you are playing keeps the version it
started with; restart Besiege to use the new one), **What's new** opens the release page in your
browser, **Not now** asks again next time. Turn it off with *Check for updates* in the VR MOD tab.
A copy installed with `install.sh` without `--copy` (links into a checkout) is never updated.

## If something is wrong

- **Logs:** `~/.config/besiege-vr/vr.log` (the OpenXR side: every 5 s headset fps, missed
  frames and game fps) and `loader.log` (starting up). The mod's own messages are in the
  game's console and Player.log.
- **Game console** (`Ctrl+K`): `vr` shows status; `vr eyescale 0.7` lowers eye resolution if
  the game is slow; `vr framerate full|half|auto` sets how the game is paced (default `auto`
  drops to half the headset's rate when the game can't keep up).
- **Overlays** that draw into the game (MangoHud, FPS counters) show up in the left eye: turn
  them off.
- **The game crashed opening a level** with Besiege VR in it: was it started through
  `run_besiegevr.sh`? The script also sets how memory is handed out, which Besiege needs with
  VR inside it.
- **HP Reverb G2 on Linux** (Wayland vs X11, 90 Hz, OpenXR default runtime):
  [HP-Reverb-G2-V2-on-Linux](https://github.com/anton-scholten/HP-Reverb-G2-V2-on-Linux).

Developers: [AGENTS.md](AGENTS.md), [docs/](docs/).

## Licence

GPL-3.0. Besiege belongs to Spiderling Studios; nothing of theirs is redistributed here.
