# Working on this repository

Notes for anyone — human or AI — changing this mod. The [README](README.md) is for
players; nothing here needs repeating there.

General Besiege modding lessons live in the shared `Besiege-Modding-AI-notes`
repository; read it before guessing at the game or the loader, and write back to it
what the next mod would want. What is learnt about the HP Reverb G2 on Linux (SteamVR, Monado, drivers) goes in
[HP-Reverb-G2-V2-on-Linux](https://github.com/anton-scholten/HP-Reverb-G2-V2-on-Linux). This file and [docs/MODDING-NOTES.md](docs/MODDING-NOTES.md)
cover only what is specific to Besiege VR.

## Why there are two programs

Besiege's mod loader refuses native code: P/Invoke, `System.Diagnostics`,
`System.IO.File` are all blacklisted, so a mod cannot load an OpenXR or OpenVR
runtime. The Linux Unity 5.4 player has no OpenVR device either (only `stereo`,
`split`, `none`), and patching the game to enable one cannot ship on the Workshop.

The mod has since left the Workshop and Besiege's loader: our own loader
(`loader/Loader.cs`) is started by UnityDoorstop before the game and starts
`BesiegeVR.dll`, with no blacklist ([docs/NATIVE-PLAN.md](docs/NATIVE-PLAN.md), step 2).
The two programs stay until the plan's step 3 moves OpenXR into the game. Until then:

- **the mod** (`BesiegeVR/`) renders both eyes through the game's own
  cameras into the game window, stamps the pose it used, and squeezes the normal game
  view and interface into a panel beside them;
- **the helper** (`helper/`, GitHub releases and bundled) is an ordinary OpenXR app:
  serves head poses over localhost HTTP, captures the window, submits the eyes at the
  stamped pose and the panel as a floating quad.

[docs/PROTOCOL.md](docs/PROTOCOL.md) is the contract between them. Change both sides
together, and bump `v=` if the wire format changes.

## Layout

```
BesiegeVR/                    installed as <game>/BesiegeVR (tools/install.sh)
  BesiegeVR.dll               built by tools/build.sh (committed: the game loads it)
  BesiegeVR.Loader.dll        built from loader/ (committed); doorstop's target
  BesiegeVRScripts/*.cs       mod source; not read by the game
    BesiegeVRMod.cs           entry point (Boot), the `vr` console command (VrConsole), VrLog
    VrKeys.cs                 keys.txt: the mod's keys; VrPaths: the config folder
    VrRig.cs                  the frame: poll, render eyes, anchor/scale, keys
    VrCompositor.cs           camera whose OnPostRender draws eyes + stamp
    VrPanel.cs                nests game cameras/canvases into the panel viewport
    VrLayout.cs               window layout and the stamp (VrStamp)
    VrLink.cs                 HTTP pose client, VrMath (handedness, projection)
    VrSettings.cs             settings.txt in the config folder
    VrCommands.cs             `vr` console command and `vr dump`
    VrPanes.cs                finds Besiege's menus on screen, one rectangle each
    VrArrange.cs              arrange mode: game shield, mouse drags, pin/reset events
    VrPace.cs                 holds the game to the headset's frame rate (or half)
    VrFanUi.cs                fans the toolbars in the game: arcs, rounded tiles, drawn-only popups
loader/Loader.cs              UnityDoorstop's target: patches Input..cctor, starts BesiegeVR.dll
third_party/doorstop/         libdoorstop.so and run_besiegevr.sh (Linux); see its README
helper/                       C++17 OpenXR app
  src/main.cpp                options, picks the platform backend; --no-xr synthetic mode (Linux);
                              beside a game it started: VR while SteamVR runs
  src/launch.*                starting the game (Steam launch option, through run_besiegevr.sh),
                              is SteamVR running
  src/xr_core.*               portable: session, swapchains, layers, frame loop, stats
  src/backend.h               what a platform supplies: graphics device, capture, copies
  src/backend_gl_x11.*        Linux: GLX context, capture thread, PBO upload, flipped blits
  src/capture_x11.*           XShm window capture (X11 / XWayland)
  src/backend_d3d11_win.*     Windows: D3D11 device, DXGI Desktop Duplication, GPU-only copies
  src/controllers.*           OpenXR actions; aim ray on the panel -> mouse, sticks/buttons -> keys
  src/input.h, input_x11.*,   injecting that input: XTest / SendInput
    input_win.*
  src/http_server.*           pose endpoint (POSIX sockets / winsock), menu list and events
  src/stamp.*                 stamp decoder
  src/xr_math.h               pose arithmetic for placing menus
  src/group.h                 button groups: row layout, ray-cylinder hit, slot -> window pixel
  src/x11_errors.*            one non-fatal X error handler for the whole process
tools/build.sh                compiles the mod and the loader with Besiege's own compiler
tools/verify-build.sh         run after editing any .cs
tools/build-helper.sh         builds the Linux helper (CMake)
tools/build-helper-windows.sh cross-builds the Windows helper with mingw-w64
tools/install.sh              links (or --copy) the mod into the game folder, with doorstop
docs/                         protocol, testing, mod-specific notes
```

## Hard rules

**Never rename a key in `VrKeys`.** Players' `keys.txt` binds by name. The names are the
ones `Mod.xml` declared while the mod went through Besiege's loader.

**The loader references neither UnityEngine nor the game.** It runs before they load and
patches UnityEngine from memory; touching a UnityEngine type there would load the unpatched
one from disk first. It takes method references through Cecil, not reflection.

**Run `./tools/verify-build.sh` after editing any `.cs`.** Still built with Besiege's own
compiler (no other C# compiler on the test machine yet), so C# 4 only: no
interpolation, `?.`, `nameof`, expression bodies, and no `enum` declarations (they
segfault the compiler). No `foreach` over `Dictionary.Values` (internal compiler
error) — keep a list beside the dictionary.

**Everything the mod changes in the game is put back when VR stops.** Camera rects,
canvas render modes, `Application.runInBackground`. VR stopping is routine — helper
closed, headset off, `Alt+V` — and must leave the game exactly as it was.

**The stamp names the pose the eyes were rendered with, not the latest pose.** Eyes
render at end of frame and are drawn the next frame by the compositor; `renderedPoseId`
travels with them. Stamping `Link.PoseId` at draw time would submit the wrong pose and
bring back rotational latency.

## Why it is built the way it is

**Eyes render from `WaitForEndOfFrame`, draw from `OnPostRender`.** Drawing to the
back buffer after `WaitForEndOfFrame` does nothing on the Linux GL player (measured);
immediate-mode drawing in a camera's `OnPostRender` works. Rendering must still wait
for end of frame, when every game camera has its final transform.

**The game's own cameras render the eyes.** Copies would lose the image effects on the
main camera. Each is posed, rendered into the eye texture and restored within the same
end of frame, local poses restored so parented cameras come back right.

**Eye renders set fieldOfView and aspect as well as the projection.** The level's image
effects (VolumetricFog, ColorfulFog, planar water reflections) rebuild world positions from
those two properties, not the matrix; left at the game's 45 degrees under a 100-degree eye,
fog sat as a band that slid against head turns and hid the mountains when looking down.

**Follow mode keeps only the camera's heading.** Pitch and roll come from the head;
inheriting the game camera's pitch tilts the horizon, which makes people sick.

**The eyes are quads, because SteamVR here does not reproject.** A picture reaches the
headset about 6 display periods after its pose is taken (64 ms at 90 Hz, game at 45 fps).
SteamVR on NVIDIA/Linux shows a projection layer at the head regardless of the pose it was
submitted with (frozen eyes moved with the head: `GET /debug/freeze`), and predicting the pose
further ahead (`--latency-ms -2`) did not help. So each eye is a quad layer, visible to that
eye only, filling the frustum it was rendered with, 50 m out. The runtime places quads by the
current head pose every frame, which is reprojection (rotation only). At the depth the mod
reports as its focus (`f=`, `--eyes-at-focus`) near content would also follow head movement,
but the menus then flickered behind the eye quads as the head moved. `--projection-eyes` brings the projection layer back for
runtimes that do reproject it.

**UnityWebRequest, not anything else, carries the pose.** It is the one network API
the blacklist allows; one request in flight at a time keeps pace with the frame rate.

**The helper's frame loop never waits on the game.** Capture runs on its own thread
(Linux) or is a GPU copy (Windows); the loop only takes what is new, and otherwise
resubmits the last eyes for the runtime to reproject. With capture and upload inside the
loop the headset held 48 fps against a 60 Hz display; with them out, 60, and upload fell
from 8 ms to 2-3 ms through a pixel buffer object. At 90 Hz (HP Reverb G2) even that
memcpy, about 20 MB of eyes, cost 5-6 ms of an 11 ms frame and held the headset at 60 fps:
the eyes now go from the capture thread straight into persistently mapped PBOs, and the
frame loop only starts the GPU copy and fences it (0.3 ms, 90 fps). No GL call is made on
the capture thread.

**`backend.h` is the whole platform boundary.** `xr_core.cpp` knows OpenXR and nothing
about GL, D3D, X11 or Win32; a new platform is a new backend and a new `Input`. The Windows
backend keeps pixels on the GPU: the desktop duplication frame is copied into
B8G8R8A8 sRGB swapchain images with `CopySubresourceRegion` (same typeless family, so no
conversion), and only the 512×8 stamp row is read back.

**Menus: the mod finds them, the helper owns where they are.** `VrPanes` reports each
menu's rectangle every frame (children of the scene's `HUD`, the block mapper, uGUI
windows); the helper crops each into its own swapchain and quad, keeps its pin and place
in `panes.txt` under its name, and applies arrange-mode events. Nothing about placement
lives in the mod, so a restarted game keeps the layout, and the menus' 2D positions in
Besiege can change without moving them in VR.

**An invisible menu is found by its pixels.** Besiege keeps some menus active with
renderers but invisible (`ZONE COMPLETE` covers the screen all the time); neither
`Renderer.isVisible` nor material or CanvasGroup alpha rules them out. With the game view
hidden the panel is cleared black, so the Linux capture marks a menu hidden when its own
area, minus smaller menus inside it, is all black. The Windows backend does not do this
yet (its pixels stay on the GPU). The mod's own mouse hit-test picks the *smallest* menu
under the pointer for the same reason.

**Arrange mode covers the game rather than switching things off.** A transparent
full-screen raycast target stops uGUI and block placement; `eventMask = 0` stops the mesh
interface. Disabling the EventSystem instead made Besiege throw every frame.

**View-pinned menus are submitted in VIEW space**, so the runtime keeps them on the head
with no frame of lag; space-pinned ones in LOCAL.

**One X error handler, installed at startup.** Xlib's default handler exits the process;
the game window vanishing mid-call (Besiege closed or restarted) used to kill the helper.

**World pointing aims the game's own picking.** Every world pick in Besiege is
`ScreenPointToRay(mouse)`. `VrPointer` gives the eye cameras a small viewport at a pixel no
menu covers, a view matrix down the controller ray (stood back by `nearClipPlane`, where
Unity starts the ray) and culling mask 0; the helper parks the mouse on that pixel. The
override is released before the eyes render and re-applied after. `vr pick` proves it.

**Menus render at full size, into a texture, and are packed.** The interface cameras keep
the whole window as viewport (legacy mouse events skip render-texture cameras) but cull
nothing for that render (`QuietPreCull`); at end of frame they render again into a
window-sized texture, and the compositor paints each menu from it into space `VrAtlas`
finds beside and below the eyes (MaxRects over two overlapping free rectangles).
Each Besiege mesh menu is then drawn again with the other menus' renderers switched off and
its rectangle copied over (`RenderMenusApart`, `vr menusapart off`): menus overlap on a
monitor (the block bar's popup over the level editor's window), and in VR that showed as
pieces of one menu inside another's panel. The composite crops by the menu rectangles from
the render, not the frame it paints in.
Measured costs and the dead ends (texture-from-pixmap, shared upload context) are in
[docs/MODDING-NOTES.md](docs/MODDING-NOTES.md); do not try them again without a new reason.

**Eyes are capped at the headset's recommended size.** Rendering and capturing more than
the display uses was the largest single cost on the test machine.

**Scenes without a world are shown as a screen.** The title screen, its settings and the
loading screens have no perspective camera to stand in (the title is all orthographic). There
the mod switches to screen mode on its own: the eyes shrink to a black corner, and the whole
game window, drawn every frame, is the one menu ("GameView") the helper floats in front of
the player. The controller ray then drives the mouse on it as on any menu. The mod starts
before the title screen (from `Input..cctor`, the first `InputManager.Awake`): `Boot` and the
per-frame update catch everything and switch VR off rather than let a fault reach the game.
The `vr` command is put into the game's console once it exists, through its private
`ConsoleController.RegisterCommand` (`VrConsole`): `ModConsole` refuses callers without a
mod manifest.

**The title screen is drawn in 3D.** It is a real 3D scene (planets with colliders) seen
through an orthographic Main Camera. Title mode draws that camera in perspective, clearing
the orthographic flag only for the render, from a point placed by the scene's depth (found
by raycasts, so zooming in on an island keeps it at arm's length; `titleSize`,
`titleDistance`). The logo and buttons (children of "HUD Cam": TITLE BIT, AlignTopRight,
AlignBottomRight) are floating menus, not 3D: Besiege re-aligns them every frame to the
corners of their camera's current view, so drawn in 3D they cling to the edges of the eyes.
Title clicks are Unity's own mouse events (`ClickBehaviour` → OnMouseOver), which raycast
with each camera's culling mask, so the world pointer keeps the mask there (`keepMask`) and
remembers which held cameras were orthographic. Screen mode remains for scenes with no
camera at all to stand in; `title3d false` brings it back for the title.

**Controllers are drawn in the game.** The helper sends each grip pose, and the runtime's
own controller model when it has one (XR_EXT_render_model; SteamVR); the mod draws it into
the eyes only, never into the flat view or the physics. Monado's WMR controllers report no
position: the helper gives them an arm model from the head.

**Steam starts the helper; SteamVR decides VR.** The mod cannot start a process
(`System.Diagnostics` is blacklisted), so the helper starts the game instead, as a Steam
launch option in front of `%command%`, and exits with it. It enters VR only while
`vrserver` runs: creating an OpenXR instance against SteamVR *starts* SteamVR, so the helper
looks for the process first. Each headset session is a fresh backend and instance; when it
ends the helper answers 503, the mod's link fails and it switches VR off by itself. A
session the player ended from the dashboard is not reopened until SteamVR restarts.
Without `--runtime`, a running SteamVR wins over the system's active runtime by hand too.

**Menus that are scene roots, behind full-screen backdrops.** The options window
(`OptionsMenu`, a `MainOptionsMenu`) and the title's mod list (`Mod List`, `ModListUI`) are
Besiege mesh UI outside `HUD` and `HUD Cam`, each with full-screen blur and click-catcher
quads. `VrPanes` finds them by name and leaves any renderer covering most of the window out
of a menu's rectangle; with the backdrop in, the options window measured as the whole
screen and was dropped like ZONE COMPLETE.

**World pointing on the title mutes the cameras above the planets.** Unity's mouse events
take the hit of the last camera that has one, and `HUD Cam` carries full-screen colliders
(`BLUR`, `CanvasBackCollider`). While a controller points into the title's world, every
other screen camera has `eventMask` 0 (`VrPointer`, put back on release), so the pick reaches
the planets.

**The game is held to the headset's frame rate** (`VrPace`). Faster wastes GPU the runtime's
compositor needs (no async reprojection on SteamVR with NVIDIA on Linux); a little slower is
an uneven cadence, which the eye quads' reprojection mostly hides. Below 60 % of the rate for
5 s it drops to exactly half; at 90 % it halved the level editor's 77 fps to 45, which doubled
latency and showed double images. It tries full again in each new scene. vsync and the game's own cap are put back when VR stops.

**Menus dock to controllers.** A fourth placement beside space and view: `PaneState.hand`,
`world` then relative to that controller's aim pose. Let go of a menu within 25 cm of the
other controller and it docks there, shrunk, on top of the menus already docked to it
(`stack`, laid out afresh every frame by `restack()`); carry it away and it is in space again
at full size. `panes.txt`'s second field is 0 space, 1 view, then `2 + hand + 2 × stack`.
Outside arrange mode every menu has handles, SteamVR-style: a thin bar below it (`@move:`,
carry and dock) and a thin L round the bottom right corner (`@size:`, scale by distance from
its centre). A carried menu stands square to the ray carrying it, facing back along it
(`carryFacing`), so one held overhead faces down. Carried within reach of the other controller, a ghost (a half-ring for a fanned bar,
a rounded rectangle otherwise; `placeGhost`, `ControllerResult::nearDocks`) shows where it would
dock. Besiege's own window dragging (`UIDrag`, `DragWindow`, `DragableUI`...) is disabled while VR
runs (`VrNoDrag`): a window dragged in the game left its crop. They are hit targets of the helper's own; a hand on one does not drive the mouse.
Runtimes take 16 layers a frame (SteamVR, Monado), so handles are no layers of their own: the
helper paints them into the menu's image, which is the menu plus see-through margins
(`paintFramed`, `Backend::framesPanes`, Linux only; Windows still draws them as quads while
pointed at). Fanned bars are measured by their buttons' click areas (`VrFanUi.FanRects`), not
everything in them: a tip showing widened the bar and its frame jumped. The settings fold-out
(`Settings`, a window of its own) is measured without its tips, which rise from it as tips of
`Settings`: they made it jump as the pointer crossed its buttons. Tips are lifted towards the
HUD camera once each and put back by the same step (`UndoLifts`): put back "if untouched", the
game's easing of the tools' nested tips kept every frame's lift until they were behind the camera.
Each menu drawn apart is drawn without the HUD's other children too (`strays`), not only
without the other menus.

**The left stick walks** where the head faces, level (`VrRig.Walk`, flag 16 in the pose answer).
The offset is the mod's own, added to the anchor, so Besiege's camera is untouched; recentring and
a new scene clear it. Besiege's WASD moved along the game camera's view, pitch included.

**Windows float in front, and beat the bars.** The pause menu (`RETURN_TO_MENU`), options,
the mod list and the block mapper (`BlockMapper`, measured alone, with its HUD child as root)
open straight ahead (`inFront()`). In the window the fanned bars lie under them and their
colliders, nearer the camera, took the windows' clicks: with the mouse on a window
(`VrPanes.IsWindow`) the bars' colliders are sent away for that frame and nothing of them rises.
Each menu drawn apart gets a texture of its own: copied back into the shared picture, the
mapper blanked half of the bars it overlaps.

**Toolbars are buttons in groups** ([docs/DESIGN-BUTTONS.md](docs/DESIGN-BUTTONS.md)). The mod
reports each button of `TopBar` and `BottomBar` (`buttonMenus`) as a pane with a group and order
(`n=...,g,o`): every transform with an enabled collider and a Besiege button behaviour, nested
ones too (blocks sit inside their category tab), measured by the collider (tooltips grew the drawn area),
found by type name strings (the loader blacklists `Type.Name`), rescanned twice a second. The
helper composes a group into one texture and shows it as one layer, a fan of upright buttons
on half-circles with a see-through background (cylinder layers looked like a bracelet; the
code is kept, switched off), because runtimes cap layers per frame
(`maxLayerCount`, logged; lowest-ranked layers are dropped past it). Group places live in
`groups.txt`. Button size in the headset follows the button's window size, not its tile.

**The toolbars are fanned in the game** (`VrFanUi`, on by default, `vr fan off`). Besiege's own
`TopBar` and `BottomBar` buttons are moved and turned onto arcs every frame, on rounded tiles;
the helper gets each bar as one ordinary menu and docks both to the left controller, the top
bar stacked above the block bar, so the button groups below are off while the fan is on. What the game places late
(tooltips, drop-downs, the skin picker, the info panel) is moved only for drawing, some of it
between `Camera.onPreRender` and `onPostRender`, with colliders left where it was drawn; never
switch a renderer off in that window (it crashed the player). A closed skin picker stays active
and is still placed, so its colliders are sent away (all but the tab): they took world clicks. In the headset the hovered button (tile and all) and
open popups and tips rise in front of their bar as menus of their own (`,L,P` in `n`); tips
nested in a sub-button (set-on-ground, reset rotation) are found too. A closed fold-out is a
hairline on the screen's edge, hidden every frame it is one. Details:
[docs/DESIGN-BUTTONS.md](docs/DESIGN-BUTTONS.md).

**Controllers are mouse and keyboard, injected.** The panel is Besiege's own interface, so
pointing at the quad and moving the real pointer to the matching window pixel makes every
menu work with no change to the mod. The bindings in `controllers.cpp` mirror
[docs/STEAM-INPUT.md](docs/STEAM-INPUT.md).

## Testing

[docs/TESTING.md](docs/TESTING.md): `--no-xr` for the link and capture, Monado's
simulated headset for the OpenXR half.
