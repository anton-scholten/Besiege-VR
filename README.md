# Besiege VR

<img src="BesiegeVR/Resources/icon.png" alt="thumbnail" width="160" align="right">

Play [Besiege](https://store.steampowered.com/app/346010/Besiege/) in a VR headset: stand
in the world beside your machine. Besiege's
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
| | Aim the right controller at a menu / the world | Mouse pointer on that menu / the game picks along the ray |
| | Aim the left controller | Points only; carries a menu by its handles |
| | Right trigger | Left click |
| | Right grip | On a menu: right click. In the world: `Delete`, removes the block or level object pointed at (held: keeps deleting) |
| | Right trigger held, sweep the ray | Box selection: a see-through pyramid from your hand selects every block or level object inside it |
| | Left grip, held, and turn the wrist | Time knob: turn clockwise for faster, anticlockwise for slower, half a turn from 0 to 200 %; a dial in front of you, a little low, shows the time scale, catching at every 25 % |
| | Left stick | Walk where you look |
| | Right stick up/down / left/right | Move yourself up / down; orbit the camera round what it looks at (push left, the view turns left). The same with the ray on a menu, where up/down also scrolls it |
| | Right stick click | Middle click: centre the camera on what you point at (and undo your walking and rising) |
| | Right stick held down 1.5 s | Reset the camera, as `F1`; from 0.3 s a dial counts it down ("RECENTER VIEW") |
| | Right A | `Space`: start / stop the simulation |
| `R` | Right B | Rotate the block or level object you are about to place (Besiege's rotate key, whatever it is bound to) |
| | Menu button | `Escape`: close, back, pause (which button on which controller: below) |
| `Alt+V` | | VR on / off |
| `Alt+=` / `Alt+-` | Left Y held + right stick right / left | Bigger / smaller world, around your head: the view stays, only how large everything looks changes; a dial shows the size (the right hand's B when left-handed) |
| Mouse wheel | Left Y held + right stick up / down | Zoom the camera in / out; a dial shows the distance |

**Controllers as machine keys:** in Besiege's key mapper, point at a key slot and press any
controller input (a trigger, grip, face button, menu, stick click or stick direction) to map it,
as you would press a key: a flamethrower on "right stick up" or on X. The slot shows its label
(`LT` left trigger, `RG` right grip, `LU`/`LD`/`LL`/`LR` left stick directions, `LS`/`RS` stick
clicks, `LM`/`RM` menu; A, B, X, Y as Besiege's own face icons). The pointing hand's trigger and grip are
not taken while mapping, since they click. Mapped inputs still do their usual job as well.

**Dragging values:** any number box in Besiege's menus (the move, turn and scale tools' steps,
the level editor's snapping, a block's settings in the key mapper, a level object's in the level
editor's modify tool) can be held with the trigger and dragged left or right. Besiege's sliders stay
as they are. A ruler (ticks on a line, the values nearest the middle readable, fading out towards
its ends) shows above it with values of interest, and the value catches on each mark. Each field
has its own marks and range, in three files in the game folder's `BesiegeVR/Rulers/`:
`blocks.txt` (block settings), `level-objects.txt` (level object settings) and `fields.txt`
(everything else, such as rotation 0, 1, 5, 11.25, 15, 22.5, 30, 45, 60, 90, 180 and the move step
0.01 to 5). Copy one into `~/.config/besiege-vr/` and edit it there to change a ruler; your lines win.
A click without dragging still types into the box as before.

**Left-handed:** "Left-handed controls" in the VR MOD options tab swaps the two hands' jobs: the
left controller points, clicks, deletes, starts the simulation (X) and turns the camera with its
stick; the right one turns the time knob and walks. Stick directions stay as they
are.

The controller buttons are named for Index, Steam Frame, Quest (Touch), WMR, HP Reverb G2, Vive,
Vive Cosmos and Focus 3, Pico 4 and Quest Pro controllers; SteamVR fits other controllers to one
of those, and its controller binding screen (for Besiege) changes any of them: "Start / stop the
simulation" and "Close / back" are actions of their own, and work from whichever button and hand
they are put on. Close / back (`Escape`) is:

| Controller | Button |
| --- | --- |
| HP Reverb G2, WMR, Vive wand | Menu, either hand |
| Quest (Touch, Touch Plus, Quest Pro), Pico 4, Vive Cosmos, Vive Focus 3 | Menu, left hand (the right one's place is the system button) |
| Steam Frame | Menu (right) or View (left) |
| Index | B, either hand (no menu button) |

A Vive wand has no A: give simulate a button there.
The buttons press Besiege's keys inside the game, so they work whichever window has the
keyboard.

**Machine keys:** while your machine runs, a menu shows every key mapped on it, drawn as Besiege's
own key caps (in rows of six). Point at a key and hold the trigger to hold that key down: fire a
cannon, steer, anything bound to a key. The keys float on their own, like the toolbar buttons, and
light red while held, from the menu or the keyboard. Like any menu it can be moved, pinned, or docked to a controller by its handles.

**God tools** (the "VR GOD" buttons in Besiege's settings fold-out, under its own GOD toggles; one at a time, click again for off): *Bats* turns both controllers into long rods
you can hit things with; *Wind* blows along your pointing ray while you hold the trigger in the
world during a simulation; *Meteor* drops a burning rock from the sky where you point, each pull of the
trigger; *Sun ray* shines a beam of sunlight down from the sky where you point while you hold the
trigger, setting things on fire.

**Toolbar arc radius** (VR MOD options tab, 50-300 %): how strongly the fanned toolbars curve; larger is flatter.

Winning a level brings the win screen up in front of you, fixed to your view, with confetti
falling all round.

Keys are rebound in `~/.config/besiege-vr/keys.txt`: `vr-toggle=LeftAlt+V`, Unity key names; `vr keys` in the console reloads it. Gamepads and other bindings:
[docs/STEAM-INPUT.md](docs/STEAM-INPUT.md).

### Menus

Each menu floats on its own: **pinned in space** (stays put in the room), **pinned to your
view** (follows your head) or **docked to a controller** (hovers above it, several stacked
one above another). Under every menu are two handles, as in SteamVR's own
windows (in Besiege's dark see-through, red while you point at one): hold the trigger on the **bar** below it to carry it (it turns to face back along your controller's ray, so you can hang one above your head; let go next to your other
controller to dock it there, anywhere else to leave it in the room; while it is close enough a
light outline shows where it will go), on the bottom right **corner** to make it bigger or
smaller. The pause menu, options, the level editor and the block mapper open straight in front
of you. Windows that only open one at a time (the title's options, mods and achievements, the
Home menu, the options from the settings panel's `...`, the credits) have no handles: they open
in front of you at one size, and the Home menu, options, mods, achievements, level settings and
loading and saving darken the world behind them and take the controllers until they close (on the
title the planets move back behind them). Lists such as the mod list scroll by dragging in them. Besiege's own dragging of windows (the level editor by its header) is off in VR: use the
handles.

A dot between the two handles pins the menu (red while you point at it): click it with the
trigger and it stays red and follows your head (**pinned to your view**); click it again to leave
it in the room where it is. "Menu window positions" in the VR MOD options tab ("Click to reset")
puts every menu back where it started.

The toolbars are laid out as fans in the game itself, on screen as in the headset: both stand
on your left controller, the tools above the blocks ("Menu window positions" puts them back there). Dock one
on the other controller to split them.
They are always fanned in VR (`vr fan off` in the console brings back Besiege's flat bars
until the game restarts).
The small buttons in a tool's corner (set the machine on the ground, reset rotation, and in the
level editor reset rotation and edit grid) take the whole of that corner of their tool, out to its
edges, so they are easy to point at.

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
