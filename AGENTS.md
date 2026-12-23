# Working on this repository

Notes for anyone — human or AI — changing this mod. The [README](README.md) is for
players; nothing here needs repeating there.

General Besiege modding lessons live in the shared `Besiege-Modding-AI-notes`
repository; read it before guessing at the game or the loader, and write back to it
what the next mod would want. What is learnt about the HP Reverb G2 on Linux (SteamVR, Monado, drivers) goes in
[HP-Reverb-G2-V2-on-Linux](https://github.com/anton-scholten/HP-Reverb-G2-V2-on-Linux). This file and [docs/MODDING-NOTES.md](docs/MODDING-NOTES.md)
cover only what is specific to Besiege VR.

## How it gets into the game

Besiege's mod loader refuses native code (P/Invoke, `System.Diagnostics`, `System.IO.File`
are blacklisted), and the Linux Unity 5.4 player has no OpenVR device (only `stereo`,
`split`, `none`). So Besiege VR does not go through the loader
([docs/NATIVE-PLAN.md](docs/NATIVE-PLAN.md)):

- **the launch script** (`run_besiegevr.sh`, the Steam launch option) preloads UnityDoorstop,
  which runs **our loader** (`loader/Loader.cs`) before the game; it patches `Input..cctor`
  and starts `BesiegeVR.dll`, with no blacklist;
- **the mod** (`BesiegeVR/`) renders both eyes through the game's own cameras, packs them
  and every menu into the game window, and hands each frame to the plugin with the pose it
  was rendered at;
- **the plugin** (`plugin/`, `libbesiegevr.so` in `Besiege_Data/Plugins/x86_64`) is the
  OpenXR side, on threads of its own in the game: it predicts poses, takes the frame on
  Unity's render thread, and submits eyes and menus to the runtime. It was a separate
  program (the helper) while the mod went through the loader; its frame loop and menu
  handling (`xr_core`, `controllers`) came over unchanged.

[docs/PROTOCOL.md](docs/PROTOCOL.md) is the contract between mod and plugin. They ship
together; change both sides together.

## Layout

```
BesiegeVR/                    installed as <game>/BesiegeVR (tools/install.sh)
  BesiegeVR.dll               built by tools/build.sh (committed: the game loads it)
  BesiegeVR.Loader.dll        built from loader/ (committed); doorstop's target
  BesiegeVRScripts/*.cs       mod source; not read by the game
    BesiegeVRMod.cs           entry point (Boot), the `vr` console command (VrConsole), VrLog
    VrKeys.cs                 keys.txt: the mod's keys; VrPaths: the config folder
    VrRig.cs                  the frame: poll, render eyes, anchor/scale, keys
    VrCompositor.cs           camera whose OnPostRender draws eyes and menus, then hands over
    VrPanel.cs                nests game cameras/canvases into the panel viewport
    VrLayout.cs               window layout
    VrLink.cs                 pose answer, VrMath (handedness, projection)
    VrNative.cs               the plugin's calls (P/Invoke) and the render event
    VrSettings.cs             settings.txt in the config folder
    VrCommands.cs             `vr` console command and `vr dump`
    VrPanes.cs                finds Besiege's menus on screen, one rectangle each; VrName: kept object names
    VrPace.cs                 holds the game to the headset's frame rate (or half)
    VrSceneScan.cs            one shared search of the scene's scripts, for all that look for some when a window opens
    VrFanUi.cs                fans the toolbars in the game: arcs, rounded tiles, drawn-only popups
    VrPreview.cs              the hovered block or level object as a turning 3D model, per eye
    VrGizmos.cs               move/rotate/scale handles sized from the headset's eye, not Camera.main
    VrHearing.cs              sound heard from the head: the game's AudioListener off, the mod's at the head
    VrOutline.cs              the hovered block's or level object's outline drawn from each eye
    VrTitleFx.cs              title: click effects hidden, DynamicText stand-in camera, credit, orbit,
                              expansions statue nearer, the star field round the player (VrStars),
                              hit boxes round the islands' levels, the black sheep behind the player (VrBlackSheep)
    VrMeshUi.cs               buttons and windows in Besiege's mesh style; drag-scrolling lists (VrDragScroll)
    VrOptionsTab.cs           the "VR MOD" tab in Besiege's options window
    VrUpdate.cs               updates from GitHub releases (VrVersion is the mod's version)
    VrLinkNotice.cs           "Link opened in your browser" window, from the loader's OpenURL count
    VrCloseButtons.cs         the mod list's, options' and achievements' close buttons, each the achievements' size
    VrTimeArcs.cs             time scale and progress arcs under the tools, the time knob's dial
    VrConfetti.cs             confetti round the player when the win screen comes up
    VrProf.cs                 BESIEGEVR_PROFILE: the mod's frame time by section (=alloc: and garbage), spike frames
    VrGameKeys.cs             the controllers' Besiege keys (Space, Escape, Delete, F1, Rotate), pressed in the game
    VrKeyMenu.cs              while simulating, a menu of the machine's keys as Besiege's key caps; a click holds the key
    VrKeyboard.cs             a keyboard in VR (HUD/VRKeyboard): types into Besiege's fields and the chat
    VrGodTools.cs             god tools: bats along both grips, wind along the pointing ray, meteor, sun ray
    VrGodButtons.cs           the god tools as Besiege-style god toggles ("VR GOD") in the settings fold-out
    VrBoxSelect.cs            box selection in 3D: a pyramid from the hand between the ray at the press and the ray now
    VrDragMark.cs             the mark of Besiege's drag god tool, in the world on what is held
    VrHaptics.cs              the controllers' vibrations: what the game does, each with a feel of its own
    VrSubButtons.cs           small buttons in a big one's corner (set on ground, reset rotation, edit grid) take that corner
    VrPad.cs                  controller inputs as machine keys (Joystick7Button0-19), mapped in Besiege's key mapper
    VrValueDrag.cs            value boxes dragged left and right with the trigger, over a ruler of snap marks
    VrRulers.cs               the rulers' marks and ranges, per field, from Rulers/*.txt
    VrBindings.cs             each controller's buttons and their jobs now, a menu beside each hand
    VrBindingIcons.cs         the inputs' pictures for it (ring with A, stick with L...), drawn in code
    VrMultiverse.cs           the multiverse screen's world held still for the eyes, the player among its bridges
    VrDiag.cs                 game.log (Unity's log, kept in the config folder), the startup block, `vr report`
    VrTestCommands.cs         BESIEGEVR_CMD=1: commands from cmd.txt for a test game kept running (tools/testgame.sh)
  Rulers/                     blocks.txt, level-objects.txt, fields.txt: each number box's ruler
  Icons/                      god-<tool>.png: the VR GOD buttons' glyphs (256 px, white on clear)
loader/Loader.cs              UnityDoorstop's target: patches Input..cctor, Input.GetKey/Down/Up(KeyCode),
                              GetMouseButton/Down/Up and inputString (the VR keyboard), Application.OpenURL, starts BesiegeVR.dll; in Assembly-CSharp
                              MKey.get_Value (analogue keys), and for tests only
                              (BESIEGEVR_TEST_NOWORKSHOP=1) WorkshopModSource.GetMods
third_party/doorstop/         libdoorstop.so and run_besiegevr.sh (Linux); windows/: winhttp.dll and
                              doorstop_config.ini; see its README
plugin/                       C++17, libbesiegevr.so / besiegevr.dll (CMake target besiegevr)
  cmake/mingw-w64.cmake       the Windows cross-build's toolchain (tools/build-windows.sh)
  src/export.h                BVR_EXPORT: what the plugin exports, on either system
  src/gl_api.h, gl_win.cpp    OpenGL past 1.1 loaded through wglGetProcAddress on Windows
  src/input_win.*             injecting input on Windows: SendInput, SetCursorPos
  src/plugin.cpp              exports (bvr_*), the VR thread: waits for SteamVR or BESIEGEVR_RUNTIME,
                              BESIEGEVR_OPTIONS, one headset session at a time
  src/steamvr.*               is SteamVR running, the config folder
  src/xr_core.*               session, swapchains, layers, frame loop, stats
  src/backend.h               what a graphics backend supplies: device, frames, copies
  src/backend_unity_gl.*      render-thread hand-off from Unity's GL context, shared context,
                              menu readback into a mapped PBO
  src/controllers.*           OpenXR actions; aim ray on a menu -> mouse, sticks/buttons -> keys
  src/input.h, input_x11.*    injecting that input: XTest into the game's window
  src/link.*                  what /frame, /model and /debug/freeze answer; the layout and events
  src/xr_math.h               pose arithmetic for placing menus
  src/group.h                 button groups: row layout, slot -> window pixel
  src/x11_errors.*            X error handler, chained to Unity's, for our threads only
  src/fetch.cpp               HTTPS GET for the updater through the system's libcurl, WinHTTP on Windows (bvr_fetch_*)
  third_party/openxr/         OpenXR 1.1.63 headers (render model extensions)
tools/build.sh                compiles the mod and the loader with Besiege's own compiler
tools/verify-build.sh         run after editing any .cs
tools/install.sh              builds both, links (or --copy) them into the game folder, with doorstop
tools/package.sh              a release tarball laid out as the game folder
tools/build-windows.sh        the plugin for Windows with mingw-w64 (plugin/build-windows/besiegevr.dll)
tools/package-windows.sh      the Windows zip and update tar, laid out as the game folder
tools/testgame.sh             a test game on Monado kept running: start (straight into the editor or a scene), cmd, shot, stop
docs/                         protocol, testing, mod-specific notes; STUTTER.md: the open
                              head-motion stutter, causes and tests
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
canvas render modes, `Application.runInBackground`. VR stopping is routine — SteamVR
closed, headset off, `Alt+V` — and must leave the game exactly as it was.

**A frame is handed over with the pose the eyes were rendered with, not the latest pose.**
Eyes render at end of frame and are drawn the next frame by the compositor; `renderedPoseId`
travels with them to `VrNative.EyesDrawn`. Passing `Link.PoseId` at draw time would submit
the wrong pose and bring back rotational latency.

**Start the game through `run_besiegevr.sh`.** Besides doorstop it sets `GLIBC_TUNABLES` so
glibc allocates from the brk heap only: Unity 5.4's allocator tracks five 4 GB address
windows and crashes past them, which the plugin's threads and libraries caused (the level
editor crashed). Do not drop it from the script.

**Never overwrite the installed `libbesiegevr.so` while the game runs.** It is mapped; an
in-place copy crashes the game.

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

**There is one mode: the player stands at the game camera.** A table mode (the world shrunk in
front of the player, `Alt+M`, left Y) was removed: players wanted to be close to the machine. Its
key names (`vr-mode`, `vr-turn-left`, `vr-turn-right`) are retired, not to be reused; settings.txt's
`mode` and `table*` lines are ignored.

**The mod keeps only the camera's heading.** Pitch and roll come from the head;
inheriting the game camera's pitch tilts the horizon, which makes people sick.

**The eyes are quads, because SteamVR here does not reproject.** A picture reaches the
headset about 6 display periods after its pose is taken (64 ms at 90 Hz, game at 45 fps).
SteamVR on NVIDIA/Linux shows a projection layer at the head regardless of the pose it was
submitted with (frozen eyes moved with the head: `vr freeze`), and predicting the pose
further ahead (`latency-ms=-2`) did not help. So each eye is a quad layer, visible to that
eye only, filling the frustum it was rendered with, 50 m out. The runtime places quads by the
current head pose every frame, which is reprojection (rotation only). At the depth the mod
reports as its focus (`f=`, `eyes-at-focus`) near content would also follow head movement,
but the menus then flickered behind the eye quads as the head moved. `projection-eyes` (in `BESIEGEVR_OPTIONS`) brings the projection layer back for
runtimes that do reproject it.

**The frame is handed over on the render thread; the frame loop never waits on the game.**
The compositor issues a render event after drawing; on Unity's render thread the plugin
blits the back buffer into one of three textures and fences it (well under 1 ms). The
plugin's frame thread has its own GL context sharing Unity's, takes the newest texture,
waits on its fence on the GPU, and copies the eyes into the swapchains; with nothing new it
resubmits the last eyes for the runtime to reproject. Menus are copied on the GPU from the
same texture with every frame (0.15 ms); only a 24 × 24 sample per menu is read back, for the
all-black test. Reading the whole menu area back to the CPU and uploading it again, as the
separate helper's capture had to, took 55 ms a cut at 4K and held the menus back a further
50 ms after every repack: hovers, tips and popups showed late or in the wrong place.
Unity's GL state touched in the render event (framebuffers, read buffer, scissor, sRGB,
texture and unpack bindings) is saved and put back. When it was a separate program, capture
and upload inside the loop held the headset at 48 of 60 fps, and at 90 Hz a 20 MB memcpy
cost 5-6 ms of an 11 ms frame; the window capture and those copies are gone.

**`backend.h` is the graphics boundary.** `xr_core.cpp` knows OpenXR and nothing about GL
or X11; `backend_unity_gl.cpp` is the only backend. A Windows (D3D11) backend existed for the
separate helper's desktop-duplication capture and was removed with it (git history, before
the plugin).

**Windows runs the same OpenGL backend: Besiege is started with `-force-glcore`.** Besiege draws
with Direct3D 11 on Windows by default; a D3D11 backend would be about 1,200 new lines (copies,
keying, blur), so the player sets the launch option instead and the GL hand-off is the same, WGL in
place of GLX. On Unity's render thread, where its context is current, the plugin makes its own
context sharing it (`wglCreateContextAttribsARB`, else `wglCreateContext` and `wglShareLists`):
sharing with a context current on another thread fails on some drivers. The frame thread makes it
current on a hidden window given the game's pixel format. `opengl32.dll` exports GL 1.1 only, so
the rest is loaded (`gl_api.h`). Without OpenGL the mod logs the launch option and does not start
the plugin (`VrNative.Start`). The plugin is cross-built with mingw-w64, everything of mingw's
linked in, against Khronos' `openxr_loader.dll` (1.1.63, vendored in
`plugin/third_party/openxr/windows`), which ships beside `Besiege.exe` (always on the DLL search
path), the plugin in `Besiege_Data/Plugins`. Doorstop is its `winhttp.dll` proxy, configured by
`doorstop_config.ini` in the game's folder: no launch script. Windows' OpenXR loader takes the
active runtime from the registry; `vrserver.exe` is looked for in the process list. Under Wine or
Proton (`wine_get_version` in ntdll) SteamVR's server is a Linux process Wine cannot see, so VR
starts whenever the runtime has a headset, as with `BESIEGEVR_RUNTIME`. Updates on Windows take
`besiege-vr-update-windows.tar`; a loaded DLL cannot be written over there but can be renamed, so
each file is moved aside (`.bvr-old`, deleted at the next start, `VrUpdate.CleanOld`). Run under
Proton 11 on Linux (Windows Besiege, depot 346014: the same Unity 5.4.0f3, plugins straight in
`Besiege_Data/Plugins`, no `x86_64`): doorstop needs `WINEDLLOVERRIDES="winhttp=n,b"` there (Wine's
own winhttp wins otherwise), and loader, mod and plugin start and the GL context is taken. Proton's
OpenXR (`wineopenxr`) waits for `HKLM\Software\Wine\VR` `state`, which its SteamVR setup
(`vrclient`'s `initialize_vr_data`) writes only with SteamVR there, so Monado gives -51. With SteamVR
the instance, system and headset come through (SteamVR/OpenXR 2.19.7, the G2), but `wineopenxr` has no
OpenGL sessions (`Unhandled graphics binding type: 1000023000`, `XrGraphicsBindingOpenGLWin32KHR`;
`xrCreateSession` gives `XR_ERROR_GRAPHICS_DEVICE_INVALID`): under Proton the Windows build cannot
reach a headset, and players there use the Linux build. The update check failed under Wine with WinHTTP 12157 (TLS); not seen on
Windows yet. Not yet run on Windows or a headset.

**A player's report is one file** (`vr report`, `VrDiag`). Three logs in the config folder, each
starting with what a report needs: `loader.log` (system, command line, the environment variables that
matter, and each installed file's size, date and md5, MISSING when absent), `vr.log` (distribution or
Windows version, Wine, the OpenXR active runtime files or registry entry) and `game.log` (every message
of Unity's log through `Application.logMessageReceivedThreaded`, repeats folded, 32 MB at most, with
the mod and game versions, GPU and settings.txt). Unity's own log is elsewhere on each system and
starts afresh each run, and players restart after a crash before anyone asks, so each file's run before
is kept as `*-previous.log` (the loader copies loader.log and vr.log, as it runs before the plugin).
`vr report` joins all six with settings.txt and keys.txt into `report.txt`, the last 256 KB of each.
No loader.log at all means doorstop never ran: the launch option.

**Menus: the mod finds them, the plugin owns where they are.** `VrPanes` reports each
menu's rectangle every frame (children of the scene's `HUD`, the block mapper, uGUI
windows); the plugin crops each into its own swapchain and quad, keeps its pin and place
in `panes.txt` under its name, and moves and pins them by the controllers' handles. Nothing about placement
lives in the mod, so a restarted game keeps the layout, and the menus' 2D positions in
Besiege can change without moving them in VR.

**An invisible menu is found by its pixels.** Besiege keeps some menus active with
renderers but invisible (`ZONE COMPLETE` covers the screen all the time); neither
`Renderer.isVisible` nor material or CanvasGroup alpha rules them out. With the game view
hidden the panel is cleared black, so the plugin marks a menu hidden when a 24 × 24 sample
of its tile is all black. The mod's own mouse hit-test picks the *smallest* menu
under the pointer for the same reason.

**There is no arrange mode.** It shielded the game (a full-screen raycast target and
`eventMask = 0`) while the trigger carried menus, A or X flipped their pin and `Alt+O` reset them;
the handles under every menu do all of that now, the pin by its dot. What only it did: move the
title's soft-keyed logo and corner menus (they stay at their default places), drag menus with the
mouse on the monitor, and place and size the button groups of `vr fan off`. The reset is "Menu
window positions" in the VR MOD options tab (`z=1`): one `StringEnumOption` whose widget the mod
finds and strips of its arrows, and whose text it sets as written (`StyleReset`; the widget puts
options in capitals). Menus not yet placed take their place from `default_panes.h` (a layout
arranged on the G2, in panes.txt's format) before `defaultState()`; fixed windows and the title's
texts are placed by code all the same. Its keys (`vr-arrange`, `vr-pin`, `vr-reset-panes`) and
key bit 16 are retired.

**The right stick over a menu moves the camera as anywhere else.** With a ray on a menu its up and
down is also the mouse wheel, to scroll lists (`Scrollbar` reads the wheel without asking where the
mouse is), and Besiege's camera zoomed with the same wheel. While the mouse is on a menu the mod
holds the zoom off through Besiege's own counter (`StatMaster.DisableCameraZoom`, `VrRig.HoldZoom`).

**The block bar's card is drawn in its own render only.** It is no child of the HUD
(`_PERSISTENT/BLOCKS/Tooltips (runtime)`), so it was no stray, and hidden from the other menus'
drawn-apart renders only while raised: on the frame it came up, fading in, it showed in the tools
bar's picture. `RenderMenusApart` hides every shown card (`VrFanUi.BlockTips`) in every menu's.

**The fan is VR's only.** `VrFanUi` moves Besiege's own toolbars, so it runs only while VR does
(`VrRig.fanShown`) and is put back when VR stops: without a headset the game has its own bars.

**View-pinned menus are submitted in VIEW space**, so the runtime keeps them on the head
with no frame of lag; space-pinned ones in LOCAL.

**One X error handler, chained.** Xlib's default handler exits the process. The plugin's
records errors from its own threads (`markXThreadOurs`) and passes everything else to the
handler that was there before (Unity's).

**World pointing aims the game's own picking.** Every world pick in Besiege is
`ScreenPointToRay(mouse)`. `VrPointer` gives the eye cameras a small viewport at a pixel no
menu covers, a view matrix down the controller ray (stood back by `nearClipPlane`, where
Unity starts the ray) and, for the main camera only, culling mask 0; the plugin parks the
mouse on that pixel. The override is released before the eyes render and re-applied after.
`vr pick` proves it. The other cameras keep their masks: the move, turn and scale handles are
`ClickBehaviour`s on `3D Hud Cam`'s layer, picked by Unity's mouse events, which raycast with
each camera's mask; with every mask 0 no handle could be grabbed.
The pointing hand's ray ends on what it meets: before the masks are taken the mod casts the same
ray against the main (or title) camera's mask, triggers and Ignore Raycast left out (the islands'
hit boxes stand in the air), and sends the distance in play-space metres (`rh=`); the plugin draws
that hand's ray no longer. It ran 30 m on through planets and blocks. The other hand's ray, on no
menu, ends on what it meets as well: the plugin sends each such hand's aim (offsets 216 and 244)
and the mod answers with both distances (`ra=`). The title's own hit boxes (the expansions, the
black hole) end a ray although they are triggers: the water world is drawn metres off its collider,
and the ray went through it. On a world's islands the sea ends both rays too (`VrTitleFx.SeaHit`, a
plane at the game sea's top out to `SeaReach`): neither `Floor` nor the copy has a collider to the
horizon, and rays ran on under the water.

**The hovered block's outline is drawn from each eye** (`VrOutline`). Besiege outlines the block
or level object under the mouse with cakeslice's `OutlineEffect`: in LateUpdate a child camera of
the main camera draws the outlined renderers into a buffer (leaving out any outside the main
camera's mask, which the pointer has at 0 then), and the main camera's `OnRenderImage` traces its
edges. For each eye, with the masks back, the effect's `LateUpdate` is run again with that eye's
buffers swapped in (already at the camera's pixel size), then its camera renders into them with the
eye's pose and projection, and the game's buffers are put back after. Without it the key mapper and
the tuning tool showed no block under the pointer. That `LateUpdate` makes a new pair of buffers
whenever the camera's pixel size differs from its buffer's and never frees the old: run with the
game's pair in place it made two a frame at the eye's size and the game's own call two more at
the world cameras' empty viewport, and with a machine loaded the game ran out of memory within a
minute. Between eyes the effect's private `commandBuffer` is taken out (`Park`), so the game's own
call returns at once; with it, Unity logged "RenderTexture.Create failed" twice a frame.

**Menus render at full size, into a texture, and are packed.** The interface cameras keep
the whole window as viewport (legacy mouse events skip render-texture cameras) but cull
nothing for that render (`QuietPreCull`); at end of frame they render again into a
window-sized texture (only when some menu is still painted from it: `WholeNeeded`; with every
menu drawn apart it is skipped), and the compositor paints each menu from it into space `VrAtlas`
finds in the window (MaxRects). When they do not all fit, only the largest shrink, down to a
common size (`cap`): one factor for all, the skin picker opening blurred every menu.
While an important (modal) window is open only it and its raised parts are packed
(`VrAtlas.ModalPane`, the plugin's `modalWindow` list): the plugin shows nothing else then,
and beside four or five other menus the options window was shrunk and blurry, or with no room
beside the kept tiles did not show at all until another menu moved.
Each Besiege mesh menu is then drawn again with the other menus' renderers switched off and
its rectangle copied over (`RenderMenusApart`, `vr menusapart off`): menus overlap on a
monitor (the block bar's popup over the level editor's window), and in VR that showed as
pieces of one menu inside another's panel. Menus left unpacked (all but the modal one while it is
open) are switched off for those renders too, and the drawing apart runs even for one packed menu:
the Home menu showed the bars' icons through it. The composite crops by the menu rectangles from
the render, not the frame it paints in.
Measured costs, and the dead ends of the window-capture days, are in
[docs/MODDING-NOTES.md](docs/MODDING-NOTES.md).

**The eyes are not in the window.** Each is its own texture at the headset's recommended
size (times `eyeScale`), handed over by making it the render target before its render event
(PROTOCOL.md). While they had to fit into the window beside the menus, a 4K window gave the
G2 1131×917 eyes for 2332×2284 recommended, and the world looked pixelated. More than the
recommended size is never rendered: rendering more than the display uses was the largest
single cost on the test machine.

**Scenes without a world are shown as a screen.** The title screen, its settings and the
loading screens have no perspective camera to stand in (the title is all orthographic). There
the mod switches to screen mode on its own: the eyes shrink to a black corner, and the whole
game window, drawn every frame, is the one menu ("GameView") the plugin floats in front of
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

**The hovered block or level object turns as a 3D model, in stereo** (`VrPreview`,
`preview3d` in settings.txt). A copy of its meshes and materials only (a block: its bar icon's
own model, `BlockButtonControl.myRenderer`, which takes the skin picked for the block: its mesh
through `SetMesh`, its texture through a MaterialPropertyBlock, copied onto the copy and a new copy
made when either changes; a level object: `LevelPrefabButton.prefab`, or its
`ghostPrefab`), on layer 31 far below the level and active only while it renders, is drawn at
end of frame once per eye, from where that eye is, through the quad it is shown on (an off-axis
frustum through the quad's corners). The two pictures go into the window as panes `Model_L` and
`Model_R` (lift 4, flags 2 and 4: one eye each), and the plugin reports that quad's pose back
(`BVRP`). Drawn into the eyes instead it would trail by a game frame, as the controllers did;
as quad layers the runtime places it every display frame. A drawn model bumps `u`, so the
plugin copies it every frame.

**Controllers are drawn by default** (`drawControllers` in settings.txt; off until 2026-12-18,
when the player chose it on). Drawn in the eyes, they are a game frame behind the hand, which on
the headset can look laggy. When on: the plugin sends each grip pose, and the runtime's own controller model
when it has one (XR_EXT_render_model; SteamVR; on by default since nothing recorded why it was
opt-in, `no-runtime-models` in `BESIEGEVR_OPTIONS` turns it off);
the mod draws it into the eyes only, never into the flat view or the physics. Besiege moves the
main camera's near plane out with the zoom (`MouseOrbit.SetNearClip`, up to 10 units), and the hands,
0.3 units from the eye, were cut away whole: the runtime's model was never seen. After the main
camera each eye renders the slice from 3 cm (play space) to that plane again (`RenderNearSlice`, a
forward camera of the mod's own, depth cleared: all of it lies in front of what the main camera drew). Monado's WMR controllers report no
position: the plugin gives them an arm model from the head. The runtime's per-part visibility
is followed only while it leaves some part showing (SteamVR reported all seven G2 parts hidden
in the level editor, and every mesh hangs from a part); between frames where the model space
is located, the model keeps its last offset from the grip rather than switching to the
stand-in, which drew both, flickering. On the title (and the islands) they are unlit and dark grey: the model's own texture
darkened to 0.55 (a copy, `LoadImage` leaves the runtime's texture readable) on `Mobile/Unlit
(Supports Lightmap)`, which the game ships, swapped in for the model's own materials and put back off
the title; untextured parts and the stand-in are `Unlit/Color` dark grey. The Standard shader, even
with a black albedo, showed the title's blue light in its reflections; an unlit black hid the buttons.
`BESIEGEVR_TEST_DARK=<shader>|<tint>` tries another.

**SteamVR decides VR.** The plugin enters VR only while `vrserver` runs: creating an OpenXR
instance against SteamVR *starts* SteamVR, so it looks for the process first (/proc, which
Steam's container shows). Each headset session is a fresh backend and instance; when it
ends the link answers 503, the mod's link fails and it switches VR off by itself. A session
the player ended from the dashboard is not reopened until SteamVR restarts, and a server is
trusted only once the same `vrserver` pid has run 5 s: SteamVR's client, inside the game, starts a
server of its own when an instance meets one on its way out, and that one crashed. What the game
starts would inherit the launch script's `LD_PRELOAD`, `DOORSTOP_*` and `GLIBC_TUNABLES`, so
`bvr_start` takes them out of the environment (`scrubLaunchEnvironment`; read once at start, the
game keeps them).
`BESIEGEVR_RUNTIME` (`monado`, `steamvr` or a manifest path) names a runtime instead, and
then VR starts whenever it has a headset.

**The title's logo and corner buttons have no background.** Their parent `HUD Cam` also holds
`Quad Big`, the planets' additive glow, larger than the screen, drawn by `Title CAm` with the
logo: each menu drawn apart hides every other child of its menu's parent (`strays`), not only
of `HUD`. Then they are drawn over black and
sent see-through by brightness (`SoftKey`, `,1` in `n`), and have no handles: they stay
where they are placed. Alpha is the brightest channel
times three, colour kept (layers are premultiplied), so text edges fade out rather than keep
a dark fringe.

**The store banner and its announcement are menus of their own** (since Besiege v1.91). Both are
children of the logo (`TITLE BIT/DLC WISHLIST`, an `OpenSteamStore`; `TITLE BIT/TB Announce Window`, an
`AnnouncementWindow` shown once), and measured into it the logo's picture took in the bottom left
banner, 1600 pixels wide. `VrPanes.AddLogoParts` reports them apart and leaves them out of the
logo's measure; drawn apart, each nested pane hides the other's renderers as the win screen's flags
do. The banner (`Title_DLC_WISHLIST`, soft-keyed like the logo) and "Join our community" with its
Discord logo (`Title_AlignBottomRight`) are mirror images low under the planet: each centre the same
way left and right of a point straight ahead of the play space (40° down, 1.2 m, 26 cm further out
than half the wider one's width each, from the eye height
the head had when the title came up, kept while it shows: from the head every frame they rose and
fell with it), both facing the origin, so turned alike; placed every frame (`placeTitleBanner`); the announcement
(`Title_TB_Announce_Window`) is a modal fixed window. Test it with
`BESIEGEVR_CLICK_UI='+HUD Cam/TITLE BIT/TB Announce Window'`.

**The title's own texts get a camera of their own** (`VrTitleFx`). "Join our community" is a
DynamicText, which pixel-snaps its position through `Camera.main` whenever that camera moves; the
world pointer holds the title camera in perspective down the controller ray, and the line snapped
to the middle of the screen at another size. Its `cam` is a disabled stand-in kept to the title
camera's own view, put back when the title is left. The same class adds the mod's credit under
"BY SPIDERLING" (a TextMesh copied in font, size and colour, two of that line's heights below it:
at 1.3 either one grown under the pointer covered the other) and brings the ring orbiting the planet
(`Mover/MAIN/Orbit`) `titleOrbitCloser` metres nearer, colliders and all; both undone with it.
The achievements list is a uGUI window (`JournalCanvas_Achievement_UI_List`) opened in front.
Mesh menus drawn apart skip the uGUI camera, or the list showed inside the logo's picture, but
keep the clearing one, or the last frame's uGUI picture showed through. The uGUI windows themselves
are drawn by the uGUI camera alone over a cleared picture: with the mesh cameras (only drawn-apart
menus hidden) the logo, corner buttons and planet glow, left unpacked while the list is open, showed
behind it.

**The button under the mouse rises in every Besiege mesh menu**, not only on the fanned bars:
the level editor's window, options, the block mapper, the title's corners. The smallest menu
under the mouse is searched for its buttons (the controllers' bindings panels left out: they lie in the
window over the level editor's object list, and its first three rows neither rose nor showed a model;
`VrFanUi.FindMenuHover`, rescanned twice a
second; a collider over a quarter of the menu and most of it both ways is a click-catcher, not a button: by area alone the title's wide ACHIEVEMENTS in its one-row menu was taken for one) and the one
under the mouse becomes a raised part (`,1,Menu`), drawn alone with its menu's own root hidden
round it. Their tips (anything named `Tooltip`) are no part of the menu's rectangle
(`VrPanes.MeshRect`) and rise as tips of their own (`,3,Menu`), on the raised icon's plane: the
level editor's list grew sideways whenever one showed.

**A button drawn through a stencil mask is not raised** (`Custom/Stencil/*`: the block mapper's
toggles, a level object's copy and paste): raised alone, without its mask, it drew nothing and rose as an
empty dark card; Besiege's own hover shows in the menu's picture instead.

**Raised tips, and raised buttons of menus that are not fanned bars, stand on a dark rounded
card** (`VrRig.DrawBacking`, nine pieces of a 64-pixel texture drawn before the raised part's
render, which then skips clearing cameras): risen over their menu, the level editor's tips and
icons were see-through wherever Besiege draws nothing behind them. Only tips and hovered
buttons, and not of the fanned bars or `Settings`, whose tips have a bubble of their own. A tip
Besiege has faded out (`Tooltip.percent`, private) stays active and is not raised: four empty
cards crowded the window's packing. A "Tooltip" with a collider is a button (`TooltipButton` in
settings): raised as a tip, it showed as a bare red square.

**Menus are see-through like on the monitor.** Unraised menus other than the game view are keyed
by brightness with alpha at least the player's menu opacity (key 3 in `backend_unity_gl.cpp`):
drawn opaque, their dark backgrounds were much darker than Besiege's translucent ones. A model's
picture (key 4) is cut hard at black. Menus of icons (the fanned bars, key 1; the level editor's
window, key 6) are opaque from 0.08 brightness: their backgrounds are at most 0.031, the blocks
and objects mostly above, and on the gentler ramp the blocks' shaded sides let the world through.
Tips and the block and object info (lift 3, key 5) are opaque wherever not black, to be read
over anything. A menu with handles is not made opaque under them (`paintFramed`): it was, and
the level editor's window ignored the opacity setting.

**The world behind translucent menus is blurred** (`menuBlur`, `mb=1`). After each eye is copied
into its swapchain, the plugin draws every translucent menu's quad, as that eye saw it from the
pose it was rendered with (`blurQuads`), filled from a quarter-size copy of the eye softened by 13
taps (`blurBehind`). The menus are placed as they are now, not when the eye was rendered; the
blur's soft edge hides the difference.

**A stalled game shows a spinner and takes no input.** A level load blocks Besiege's frame whole.
With no new eyes for 0.3 s (not `vr freeze`), or while the mod reports a load (`b=1`), the plugin shows a turning ring a metre ahead in
VIEW space and passes the controllers `focused` false, so nothing is clicked into the frozen
window to land on the next scene. Opening the level editor does not stall: Besiege loads it
asynchronously for about 10 s with frames still coming, so the mod reports `b=1` while
`Application.isLoadingLevel`, `BesiegeEntryPoint.loadingLevel` or `StartGameButton.isLoadingLevel`
is set, and 1.5 s after (the scene's first frames still hitch).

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
latency and showed double images. The rate is the highest given in the last 10 s, not the latest:
the runtime's display period doubles or triples in SteamVR while frames are missed ("predicted 22 ms
ahead" in vr.log), 90 Hz read as 45 or 30, and the game was held to 45, 22 or 15 fps just when it was
behind (`BESIEGEVR_TEST_RATE=1` imitates it). It tries full again in each new scene. vsync and the game's own cap are put back when VR stops.

**Menus dock to controllers.** A fourth placement beside space and view: `PaneState.hand`,
`world` then relative to that controller's aim pose. Let go of a menu within 25 cm of the
other controller and it docks there, shrunk, on top of the menus already docked to it
(`stack`, laid out afresh every frame by `restack()`); carry it away and it is in space again
at full size. `panes.txt`'s second field is 0 space, 1 view, then `2 + hand + 2 × stack`.
Every menu has handles, SteamVR-style: a bar below it (`@move:`,
carry and dock), an L round the bottom right corner (`@size:`, scale by distance from
its centre) and between them a dot (`@pin:`, a click: pinned to the view, red, or back into space;
red too while a ray is on it, as the others;
a docked menu goes onto the view), 6 mm thick with round ends (each a capsule of one-row scissor
clears), the L's two legs equal, 6 % of the menu's diagonal (2-5 cm, `cornerLeg`), Besiege's red
while a ray is on one or a hand holds it (`ControllerResult::litHandle`; a pane is copied
again when that changes). Each is hit 12 mm beyond what is drawn but never over the menu:
the L is hit as its two arms. One layout places all three (`handleLayout`, for painting and hits);
where the stretch between bar and L is under three line widths (narrow menus, under about 7 cm)
the L's legs shrink first, then the bar, then the bar slides left into the margin, and each is hit
only up to halfway to the next: the dot was left out there, and a narrow menu could not be pinned.
Menus with room keep the handles as they were. A carried menu stands square to the ray carrying it, facing back along it
(`carryFacing`), so one held overhead faces down. Carried within reach of the other controller, a ghost (a half-ring for a fanned bar,
a rounded rectangle otherwise; `placeGhost`, `ControllerResult::nearDocks`) shows where it would
dock. Besiege's own window dragging (`UIDrag`, `DragWindow`, `DragableUI`...) is disabled while VR
runs (`VrNoDrag`): a window dragged in the game left its crop. They are hit targets of the plugin's own; a hand on one does not drive the mouse.
Runtimes take 16 layers a frame (SteamVR, Monado), so handles are no layers of their own: the
plugin paints them into the menu's image, which is the menu plus see-through margins
(`paintFramed`, `Backend::framesPanes`). Fanned bars are measured by their buttons' click areas (`VrFanUi.FanRects`), not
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

**The settings fold-out stands over what it overlaps.** Quad layers have no depth: they are drawn
in submission order, and the ray takes the nearest hit. The fold-out (`Settings`) and the level
editor's window (`Snap_left`) are both placed straight ahead and moved by hand, so it could sit
behind the window, or be drawn first and covered. The plugin draws it after the other menus
(`drawOrder`; sorting all menus by distance disagreed with the ray for hand-docked bars) and `settingsDistance` moves `Settings`, per frame and never saved, 3 cm nearer the
head than the nearest menu it overlaps as seen from the head (`kStepIn`). In the mod's packing it
was always present (`Settings` in the `menus:` line) and the black-pixel probe did not hide it on
Monado (576 samples, about 50-70 black), so the loss was placement.

**The two fanned bars never share a game pixel.** They fan from opposite edges and in a 1440-pixel
window crossed on the flanks; the pointer's pixel then belonged to two buttons (the cog took the
Boulder's click, the block bar was hovered over the top bar's lower part), and hiding the other bar's
colliders per frame did not tell which the ray was on. `VrFanUi.SeparateBars` (every 15 frames) lifts
the top bar (`topUp`, only ever more, at most 240 of the 360 pixels `Top` keeps for its drop-downs)
until no top-bar button's click area, 12 pixels wider, meets a block-bar button's. While the mouse
is on a button of one bar the other's colliders are sent away as well (`hoverBar`).

**Windows float in front, and beat the bars.** The pause menu (`RETURN_TO_MENU`), options,
the mod list and the block mapper (`BlockMapper`, measured alone, with its HUD child as root)
open straight ahead (`inFront()`). In the window the fanned bars lie under them and their
colliders, nearer the camera, took the windows' clicks: with the mouse on a window
(`VrPanes.IsWindow`) the bars' colliders are sent away for that frame and nothing of them rises:
beyond their camera's far plane, straight back along its ray. Sent up out of the view, Besiege
hid every button's icon, and the bars flickered to bare tiles as the pointer crossed a window.
Each menu drawn apart gets a texture of its own: copied back into the shared picture, the
mapper blanked half of the bars it overlaps.

**Toolbars are buttons in groups** ([docs/DESIGN-BUTTONS.md](docs/DESIGN-BUTTONS.md)). The mod
reports each button of `TopBar` and `BottomBar` (`buttonMenus`) as a pane with a group and order
(`n=...,g,o`): every transform with an enabled collider and a Besiege button behaviour, nested
ones too (blocks sit inside their category tab), measured by the collider (tooltips grew the drawn area),
found by type name strings (the loader blacklists `Type.Name`), rescanned twice a second. The
plugin composes a group into one texture and shows it as one layer, a fan of upright buttons
on half-circles with a see-through background (cylinder layers looked like a bracelet and
were removed), because runtimes cap layers per frame
(`maxLayerCount`, logged; lowest-ranked layers are dropped past it). SteamVR also caps the
swapchains alive at once (`XR_ERROR_LIMIT_REACHED`); every raised part is a menu with its own, and
unseen menus kept theirs for `kForgetFrames`, so a block's model and card came only seconds after the
hover. At the limit the swapchain of the menu unseen the longest is freed and creation tried again
(`freeUnseenSwapchain`); `BESIEGEVR_TEST_SWAPCHAINS=<n>` imitates the limit on Monado. A player's
SteamVR session refused a swapchain with only 4-7 menus up, the Paint tool's list among those left out:
the plugin's own fixed swapchains were eight (eyes, cursor, two ray colours, bar colour, spinner, ghost).
The cursor and the handles' colour now share one (`solids`, a 64 × 16 picture, each square its own
`solidRect`), and the spinner's and ghost's are destroyed after 180 frames unused, so seven are fixed
and two come and go. The rays keep one swapchain each (`rayColor`), one colour all over: SteamVR
mipmaps quad layers, and a ray 3 mm wide and up to 30 m long drew from the atlas's smallest mips,
where its square ran together with the cursor's black; on the G2 the rays showed only on menus
(short), never into the world. Monado showed them either way. The rays fade out like SteamVR's (`kRayFade`, 3 m, never drawn
further; 0.6 m was too short; the cursor still marks what they are on): each its own tall thin swapchain (4 x 256, so mips
keep the fade along it), cropped to the ray's length, with source alpha; image row 0 is the quad's far end
(measured on Monado). Drawn to what they met, up to 30 m, they crossed the whole view. A refusal logs the count alive and the menus holding one (`the runtime refused`
in vr.log), and the stats line shows the count: SteamVR's real limit is not known. Group places live in
`groups.txt`. Button size in the headset follows the button's window size, not its tile.

**The toolbars are fanned in the game** (`VrFanUi`, on by default, `vr fan off`). Besiege's own
`TopBar` and `BottomBar` buttons are moved and turned onto arcs every frame, on rounded tiles;
the plugin gets each bar as one ordinary menu and docks both to the left controller, the top
bar stacked above the block bar, so the button groups below are off while the fan is on. What the game places late
(tooltips, drop-downs, the skin picker, the info panel) is moved only for drawing, some of it
between `Camera.onPreRender` and `onPostRender`, with colliders left where it was drawn; never
switch a renderer off in that window (it crashed the player). A closed skin picker stays active
and is still placed, so its colliders are sent away (all but the tab): they took world clicks.
Open or closed is the picker's own `PrefabVisualUI.collapsed`: measured from what was drawn, a
render with the other menus switched off (drawing menus apart) found it closed and sent every skin
away, and no skin could be picked. It stands upright above its block, not turned with it (turned, it
swung far to the side on the bar's flank). The interface is not drawn every frame: on a frame without
a render the last render's collider places are applied first (`KeepDrawnTargets`), as a render's
own are, before anything hidden sends colliders away. In the headset the hovered button (tile and all) and
open popups and tips rise in front of their bar as menus of their own (`,L,P` in `n`); tips
nested in a sub-button (set-on-ground, reset rotation) are found too. A closed fold-out is a
hairline on the screen's edge, hidden every frame it is one. Details:
[docs/DESIGN-BUTTONS.md](docs/DESIGN-BUTTONS.md).

**The time scale and progress are arcs under the tools** (`VrTimeArcs`, placed by `VrFanUi.PlaceArcs`;
their ends are half discs: whole ones lay over the translucent band's end and drew a dark spot).
Besiege's time slider tile and its `DestructionBar` are not drawn and their colliders are sent away;
the arcs are meshes under `TopBar` on the buttons' layer (the bar's root is on another, whose camera
was null), measured into `FanRects`, their place kept whether the level has progress or not. The
slider stays Besiege's: `TimeSliderView.SetAuto(false, false)`, then `SetPercentage(0..2)`, which
does nothing while the view's private `autoModeActive` is false (only while its own knob is
dragged), so that is set true first. Read back `TimeSlider.percentagey × 2`, not
`delegateTimeScale`, which stays 1 while building. The time-scale arc takes the mouse (a MeshCollider
over it keeps the click from the world), but not with the mouse on a window (`VrTimeArcs.Mute`): it
lies under the win screen in the game window and took the clicks on parts of "Main menu" and "Next
zone". Nor with the mouse on a popup raised from the bars (`VrFanUi.MouseOnPopup`: a fold-out, a tool's
options, symmetry): the arc's drag starts from the band's own geometry, not its collider, so muting
needs its own flag (`muted`), and the click on "view machine key mapping" turned the time scale; every
bar collider outside that popup is sent away for the frame too (`SendAwayBut`). The progress arc fills in Besiege's red; the left grip (anywhere: it is nothing else) is a
knob (`ControllerResult::knob`, flag 64 at offset 212): wrist roll about the aim axis, 90° for
100 % (180° from 0 to 200 %). Its dial is `VRTimeKnob`, a HUD child, which the plugin pins to the view
(`knobDial`, `dialState`): 0.6 m straight ahead, 15° below the line of sight, submitted in VIEW
space so it holds still against the head; over the left controller it had to be watched while the
wrist turned. No handles, no clicks;
keyed as the fanned bars' tiles are (key 1: it is a disc of their tile; key 5 made it darker and
more opaque than the bars), kept out of the menu blur, which drew a blurred rectangle
round it, and submitted with alpha (`seeThrough`), without which the disc stood in a black
square. The time-scale label is Besiege's font at 48 px just under the arc. Besiege's own
progress bar (`HUD/ProgressBar`) is no menu while the fan is on: in the sandbox it floated as an
empty strip. In the level editor (`StatMaster.isMP`) Besiege shows its bar whenever the level
simulates, goal or none; there the progress arc shows only for a level with objectives
(`WinCondition.fullObjectiveObjectCount`) or once progress is made. The arc eases `percent` itself
(0-100): Besiege's own `smoothPercentage` follows only while its percent box is drawn, so it
stayed at 6 and the arc showed a stub. `BESIEGEVR_TEST_KNOB=<degrees a second>` holds
the knob turning, for a test without controllers.

**Controller buttons press Besiege's keys inside the game, not through the X server.** XTest
keys go to whichever window has the keyboard focus, and with a headset on that was often SteamVR's
or a terminal: A, B and the right grip's Delete did nothing. The plugin sends the keys it holds as
bits (offset 272: Space, Escape, Delete, F1, Left Shift) and `VrGameKeys` hands each change to the
loader (`Loader.SetKey`, by reflection), whose patch of `Input.GetKey`, `GetKeyDown` and
`GetKeyUp(KeyCode)` answers true for it from the next frame on (`Time.frameCount` is passed in by
the patched IL, so the loader still references no UnityEngine). Besiege reads every control,
machine keys included, through those three. The mouse stays XTest: it goes to the window under the
pointer, which the plugin has just moved onto the game. Simulate (`simulate`, A and X, read from the pointing hand only) and close (`close`, the menu
button: both hands on the G2's controllers, the left on Touch-style ones whose right menu place is
the runtime's system button, the Steam Frame's menu (right) and view (left), B on Index, which has
neither) are OpenXR actions of their own; Escape is pressed only by the other hand's (the pointing hand's
shows the mod's keyboard, `VrKeyboard`, read from the pad bits: so Index's right B and the Frame's right
menu show it, and on Touch-style controllers, whose right menu is unbound, nothing does; on a world's
islands, the sandboxes' and the expansions', where Escape does nothing, the other hand's menu button
presses the back arrow, `HUD Cam/BackArrow`, a `StartGameButton`: `OnClicked` then `OnClickReleased`,
`VrRig.MenuBack`, test command `back`; on the title's sandboxes and expansions views, which are the title
scene moved by `PlanetSandboxToggler`, its private `backToPlanetObject` (`BACKTOPLANET`, clicked by
`SendMessage`); on the multiverse screen its BACK, `Canvas/MultiverseMenu/CloseButton`'s `onClick`; on
the title itself Escape closes the open window), so SteamVR's binding screen can put them anywhere. A
suggested path a profile lacks makes the runtime refuse the whole profile: the paths are checked
against Monado's `bindings.json` and Valve's Steam Frame docs (`valve/frame_controller_valve`,
`XR_VALVE_frame_controller_interaction`). Rotate (`rotate`, B, or Y left-handed; the Frame's d-pad up on
the left; none on Index, whose B is close) presses whatever Besiege's own Rotate control is bound to
(Controls, Building, `R` by default: `OptionsMaster.CustomControls.Building[2]`, key bit 64), which
turns the block or level object about to be placed and spins a build surface under the pointer. The other
hand's X (A left-handed, the `machine-key-x` action, name kept so saved SteamVR bindings keep it)
presses Besiege's Flip control the same way (`Building[1]`, F by default, "flip or reverse hovered
block": a wheel's or motor's direction, a piston's side; key bit 128), only while building: simulating,
F may be one of the machine's keys and X is a machine key itself (`VrPad`).
The other hand's Y (B left-handed), held, turns the right stick into the world's size and Besiege's
zoom, and the stick neither turns nor rises meanwhile (`VrRig.sizeHeld`, read from the raw inputs at
offset 280). Sideways sizes the world about the head (`ScaleWorld`, right bigger, 1.8 times a second
at full tilt; `Alt+=` and `Alt+-` step by 1.25): the head keeps its place in the world, through the
walk offset, so only the eyes' spacing and the hands' reach change and the view stays put. Up and
down zooms Besiege's camera (`ZoomCamera`, `MouseOrbit.distance`, twice a second at full tilt, up is
in). Until the wheel is first turned in a level Besiege eases the distance back to the level's start
every frame (private `resettingScrl`, cleared by a scroll), so the zoom clears it too. X and Y held
alone sized the world about Besiege's camera focus, moving the player: players wanted the stereo
alone. The time knob's dial shows the world's size ("WORLD SIZE", 1/8 to 8 by powers of two) while it
changes, and the zoom ("ZOOM", the orbit's distance in metres, the band full at Besiege's nearest)
while that changes (`VrTimeArcs.Zoom`, `VrRig.ZoomShown`). `BESIEGEVR_TEST_KEYS="bits@seconds[~hold];..."` presses them for a test without
buttons (bit 1024: the right stick).

**Only the pointing hand drives the mouse.** The other hand has jobs of its own: its grip is the
time knob anywhere, its stick walks; its trigger presses nothing (it held Left Shift, Besiege's
add-to-selection modifier, which players did not need beside the box selection). Its ray still points and carries menus by
their handles, but never takes the mouse: on the bars docked to it, it had taken the mouse from the
pointing ray in the world, and that trigger clicked the bar. The pointing hand is the right one;
`leftHanded` in settings.txt (the options tab's "Left-handed controls", `lh=1` in the request)
swaps every role in `Controllers::update`, sticks included, without turning any stick's axes.

**The world pointer's pixel stays put.** `VrLayout.PlacePointer` keeps it while no menu covers it,
and never moves it while a mouse button is held (Besiege starts a box selection when the cursor
travels `Screen.height / 80` with the button down, and deselects all). And no menu is measured
through a camera the pointer holds (`VrPanes.CameraFor`): in the key mapper a `3D` HUD part drawn
by `3D Hud Cam` measured inside the pointer's own square, covered it, and the pixel flipped between
two cells every few frames; each flip left the mouse outside the picking camera's viewport for a
frame, and a block held with the trigger flickered between selected and not.

**Controllers are mouse and keyboard, injected.** The panel is Besiege's own interface, so
pointing at the quad and moving the real pointer to the matching window pixel makes every
menu work with no change to the mod. The bindings in `controllers.cpp` mirror
[docs/STEAM-INPUT.md](docs/STEAM-INPUT.md).

**Menus in space face the play space's origin.** The title's `Title_*` panes are turned every frame
to face the LOCAL origin (the recentre point), not the head where it was when they were first placed:
the logo kept a 7 degree lean that way. Fixed windows are upright and face, level, the head where
they opened (`PaneState::facesFrom`): turned to the origin, the mod list, raised to the logo's height,
leant back as if hung from the ceiling, and one opened ahead of a head off the origin stood turned.

**Windows that cannot be open together stand fixed in front.** The title's options, mod list and
achievements, the Home menu (`RETURN_TO_MENU`), the level's options, the credits, the destroy
question (`DestroyConfirm`), the link notice and a level's opening name and description
(`LevelTitle`: at the horizon, not modal, hidden by its pixels when it fades) are `fixedWindow`s in the plugin: no handles,
placed by `placeFixed` when first seen or after 30 frames unseen, at the mod list's scale. On the
title they stand towards the logo and the planet under it (its bearing from the head), at eye height,
upright, facing the head level, at the distance and size they have in a level (the achievements from a
level's Home menu): under the logo they stood above the view and the mod list leant back, and straight
ahead of the head they opened wherever it happened to look; while an important one is open the mod moves
the title's eye 2.5 times further from the planets (`VrRig.titlePush`, eased over a fifth of a
second), so the window stands in front of them. Elsewhere they stand straight ahead. The black-sample probe never hides them: the title's options window is mostly
empty and measured as hidden.
The important ones are modal (`modalWindow`, `VrPanes.IsModal`): the Home menu, the big options
(title and level), the title's mod list, the level editor's level settings (`LEVEL_SETTINGS`), the destroy question, the level editor's "delete the level?"
(`CLEAR_LEVEL_WARNING`), loading and saving (`FileBrowserView`), a skin pack's settings
(`SKIN_PACK_WINDOW`, `SetupSkinPackWindow`, opened by "modify pack settings" in the skins' browser:
while it is open the browser is not reported, or it showed alone, or under it see-through; its block
list hides the rows scrolled out under two depth masks, `MaskShaderLate` quads 874 px high, which
`MeshRect` leaves out and counts as reaching on to the screen's edge on their side, cutting what lies
beyond: counted, the window measured the whole screen high; that cut is made in this window only:
made for every menu, it took the level editor window's header off and left a dark band under the
block bar), the achievements (`JournalCanvas_`
on the title, `Canvas_Achievement_UI_List` from a level's Home menu) and the link notice. They
are shown twice as large (`important`, not saved), with room round their content (`VrPanes.Margin`)
except the destroy and clear-level questions and the title's mod list, whose own dark card is their window (with room, a
ring of the translucent floor stood round the card), but never wider than 1.4 times their distance
(about 70 degrees): the file browser is the whole screen wide and ran out of the view. The file
browser (machines and levels, load and save) is measured at least 0.9 of the screen wide and 0.55
of that high, two rows of saves (`VrPanes.TwoRows`), so all four open the same size with room
round the cards; Besiege's ends at its last row. One opened
over another (achievements from the Home menu) stands 0.15 m nearer. The file browser's tabs come
again as a canvas across the top of the screen (`Tabs…Canvas…`); that copy is left out
(`VrPanes.DuplicateTabs`), the browser shows its own. While one is open it is the only menu
drawn (the rest could not be used and showed through), only it takes the controllers, and the mod
darkens the eyes (`VrRig.DimEye`) while `VrPanes.ModalOpen`. Outside the title they stand where the
play space faces (LOCAL -Z), not where the head looked. A veil quad near the head darkened the
world first; Monado did not draw a quad much wider than the view that close. The destroy
question's lines are named `TooltipText`: not tips (`VrPanes.InTooltip`, `FindRaised`).

**The block mapper's slider lines are lightened while VR runs** (`VrSliderLines`). `Slider/Background`
(material `BMSlider`, `Custom/Stencil/Alpha Blended`, tint black at 0.235) is dark on a translucent dark
backing that the world lightens on the monitor; drawn over black and keyed by brightness, line and
backing came out alike and the level objects' sliders showed no line. Its tint is a mid grey while VR
runs, found through `SliderSelector.sliderBackground` when a window opens or closes, put back at stop.

**The multiverse menu is an important window** (`Canvas_MultiverseMenu`: browse, create and join,
the scene `MasterSceneMultiplayer`): fixed straight ahead, upright at eye height, larger, with 48 px of
room round it. It is the scene's own menu, as the logo is the title's, so the world is not dimmed for it
(`ModalOpen` leaves it out): the scene, two statues round a black hole over floating islands, stands
lit behind it, where Besiege's still camera looks, the play space's forward. That world
(`Main Camera/EnvRoot`: bridges, statues, black hole, star sphere) is a child of Besiege's camera, and
the eyes are rendered by posing that camera at the head: the world went with every head movement. For
each eye's render it is set back where Besiege has it (`VrMultiverse.Hold`) and put back after
(`Release`). The player stands in line with the first bridge section ahead (`bridge*` meshes within 17
degrees of the view's line: crystals hang among them, and a nearer bridge stands off to the left), 10 m
short of its near end and 10 m over its top (`VrMultiverse.Offset`, added to the anchor), not at Besiege's
camera, 90 m short of it. The mods question
(`Canvas_Mod Mismatch Screen`, `ModMismatchUI`: "the server uses different mods!", match mods and join)
is an important window over it, dimming the world, measured as its own card (`CardRect`: title bar, the
match row and the list's rectangles, no margin): measured by what it draws, with room round it, it had a
second edge round its card and grew whenever Besiege grew a hovered button. While it is up the multiverse menu is not reported
and is hidden by a `CanvasGroup` of the mod's own (`VrPanes.HideUnderMismatch`; both are uGUI on one
camera, and its tabs showed through the question), destroyed when the question closes or VR stops. The
group only stops raycasts, never `interactable`: Selectables keep what a group last allowed, removing it
tells them nothing, and after a refused join the menu grew under the pointer but took no click.
Besiege's notice that slides in at the top (`Canvas_GenericUIPopup`: "connecting...", "connection timed
out!") is, on this screen only, an important window too (`Multiverse_Notice`), alone in the middle of the
view wherever the head looks (`placeFixed`), the multiverse menu hidden under it the same way. Over the
mods question (its "You will need to restart the game for the mod(s) to be unloaded.", text 3570, shown
10 s at the bottom when a mod is disabled there, `ModMismatchEntry.OnDisableClicked`) it stands on the
question instead, turned as it is, 15 cm nearer the head (`kNoticeStepIn`), and is drawn after it: in the
middle of the view it stood in the question's own place and the two quads crossed. It counts
only while mostly on the screen: slid away above it, it stays active, and the menu stayed hidden for good. Its BACK, in the screen's top left corner, is moved beside the title at the list's left edge
while VR runs (`VrPanes.TuckBack`, put back at stop): measured where Besiege has it, the menu had an
empty column beside the list. It is measured without its tips and no wider or lower than its panel
(`MultiverseUINew`): refresh's tip and the hovered DIRECT CONNECT tab (`ScaleOnMouseOverUIAuto`) ran
past the list, and the menu changed size under the pointer.

**The multiplayer windows in a level are placed for reading.** The small menu bottom right
(`AlignBottomRight`: server, invite, chat) stood by default 1.5 m below the head, at the floor; its
default is now 0.62 m out, low and left of the view (the level editor's window stands to the right), at
1.6 times, with 20 px of room round its icons. The chat (`Canvas_ChatView`) defaults 0.75 m out, left, at
1.5 times. `kDefaultsRevision` in `default_panes.h`: panes.txt starts with `revision N`, and a file of an
older revision drops its saved places of the menus listed in `kRevisedDefaults` with a later revision,
once, so players get a changed default (revision 3: the title's logo, set 4.4 degrees right, straight
over the planet, which had looked left of centre under it; and the keyboard). The chat is measured as its container (`CardRect`), no room round it, and moved 120 px in
from the screen's corner while VR runs (`TuckChat`); its tips opened downwards, under the input bar and
off the screen (opened upwards, centred, the invite's still ran past the right edge), and open to the
left of their button over the input bar, inside the container (`TooltipUIAuto.Direction`,
`OnValidate()`), all put back at stop. Besiege draws its panel 0.09 grey at 51 % over a blur; keyed at the
menu opacity, the bright sky through it left Besiege's grey lines ("GLOBAL", server lines) hard to read,
so its floor is at least `kChatOpacity` (0.93, `backend_unity_gl.cpp`). The host's server management (`Canvas_ServerManagementMenu`) is an important fixed window
measured by `title` and `(panel)`, with 48 px of room: by what it drew, hovered tabs and their tips
changed its size. Its cross, in the screen's corner far from the panels, stands at the panels' right edge
level with the title while VR runs (`TuckClose`) and is grown 1.6 times (`VrCloseButtons.ServerFactor`);
uGUI crosses' `ScaleOnMouseOverUIAuto` rest scale (`InitialScale`) is grown with them, or the first hover
put them back. Tested as LAN host in the level editor; not yet as a client.
The packer keeps each menu in last frame's tile, and tried a larger size only around those: the server
window opened shrunk to 0.8 (the bindings panels' tiles stood where it needed room) and stayed blurred
while open. A larger size that fails around the kept tiles is tried packed afresh (`VrAtlas.PlaceAfresh`).
`VrAtlas.ModalPane` must list what the plugin's `modalWindow` does: the server window and the multiverse
ones were missing, and were packed beside every other menu at under half size.

**Menus have backs.** Runtimes draw quad layers from the front only (Monado, measured; SteamVR
too), so a space-pinned menu seen from behind (`seenFromBehind`) is submitted turned round
(`turnedRound`). Menus with a background show their back as their shape only, filled with
Besiege's dark menu background at the menu opacity: no icons, no text, no blur (the fanned bars'
backs are their tiles). When a back menu's picture changes the plugin redraws it through
`Backend::backSide` from a full-size copy of its own picture's alpha; its raised parts are not
drawn and it takes no clicks. Soft-keyed title text (logo, corner buttons) and tips keep their
picture, so they read the right way round from behind; a block's 3D model (lift 4) stays, placed
on the turned quad. No extra layers; `BESIEGEVR_TEST_BACKS` shows every back image unturned, for
a test with a still head.

**"Link opened in your browser, check your desktop!"** `Application.OpenURL` is an internal call
with no body; the loader gives it one that counts the links (`Loader.UrlsOpened`) and calls an
internal-call overload `OpenURL(string, bool)`, which Mono binds to the same native function
(by class and name: Unity registered no signature). `VrLinkNotice` polls the count and shows a
uGUI window (pane `BesiegeVRLink_Notice`, modal) for 5 s or until OK. Test with a fake `xdg-open`
first in `PATH`, or the browser opens on the desktop.

**Tips on the fanned bars rise upright, against their own button.** A tip turns with its tile on
the arc; each is turned upright about its own pivot for the frame's draw and put back with its lift
(`VrFanUi.UndoLifts`): set-on-ground's and reset rotation's labels read at a slant. Then one rule
for every fanned tip (`BesideOwner`): on the side Besiege has it, its facing edge 4 px from the click
area of the button whose `Tooltip` shows it, centred along that edge. Kept at Besiege's flat-bar
offset, a tip stood over the next tile with its arrow pointing past its button. Buttons turned only
while drawn (info, more/toggles: `TurnAtDraw`) carried their tips round with them: slanted, off the
button and cut by a tile measured upright; their tips are held where they were placed for the draw
(`heldTips`), and the hovered one's tile is measured as its rectangle turned both ways about its
middle, or its corners were cut off.

**Fold-out panels (info, more/toggles) hang upright under their button.** Their button turns only
while drawn, and its panel, a child, is held upright with the tips (`heldTips`): turned with it, the
info panel hung at a slant into the time arc and its picture, measured upright, cut it off. Open or
closed is the button's own `ToggleSettings.settingsOn` (`ToggleOf`, by `settingsParent`): the info
panel's backing is sized to end where the bar was, above the button, and the old test (backing above
the button means closing) hid the open panel every frame. The keys, centre-of-mass and aero toggles,
which Besiege puts in screen terms where the bar was, are carried when nearer that place than the
button, measured without their tips (the centre-of-mass toggle's wide tip put it off both). A raised
part's rectangle is where it was drawn (`DrawnRect`): the interface is drawn by the drawn-apart renders
only, each with the others' renderers off, after `FindRaised` runs, so the last such render's rectangle
counts for a few frames, and of a frame's renders the one showing most of it (`NoteDrawnOnce`: a tip's
own render showed only the centre-of-mass toggle). A fold-out is measured without its tips, and while it
is open its button's own tip is not raised: under the button, it covered the panel's top toggle.

**Tips in a popup are the popup's** (free build, allow intersection, centre of forces, keys, aero,
symmetry's pivot). In a fold-out the tips are the panel's own children and their buttons siblings, so
the `Tooltip` showing one is searched in each ancestor's subtree (`OwnerOf`, kept 4 s): searched in its
parents only, none was found, a faded tip counted as shown (free build's card twice) and none was put
beside its button. The panel is held upright for the draw and its tips go with it, not held apart:
set first and then moved again with the panel, they stood at a slant and off their toggle. A tip is put
beside its owner's click area unless the owner draws far from it (the toggles Besiege places in screen
terms and the mod carries with their button, symmetry's pivot: their colliders are kept where drawn);
then beside what the owner draws (`BesideOwner`), or the tip was moved twice and off the screen. Tips
nested in a button's popups have their drawn rectangle noted every render (`popupTips`). A popup's
picture leaves its tips out and they are sent with the popup's own anchor (`AdoptTips`): the plugin
shows popups 1.6 times their size, grown from their tool, and moves a tip with the same anchor along,
wherever it is; going by place, a tip beside the panel stayed at its size and off its toggle. A raised
part's tile may shrink after a second (`Settle`, `shrinkSince`): the first frame a panel opens it is
measured where the game has it (info's, joined with its far-off toggles, 700 pixels wide), and that tile
stayed while it was open. A tip whose text runs out of its own bubble (symmetry's pivot, its two lines
below the card) stands on the dark card (`Raised.Backing`, `Overflows`).

**Advanced building changes the tools bar.** Without it Besiege shows the ground tool, the eraser and
the bounds toggle instead of mirror, paint and symmetry (`TopRows` names them, or they piled onto the
middle row), and `AdvancedUIController.Toggle` moves the info button and the bin and shifts the blocks
after the build surface along by one, writing `localPosition`s the fan had set. A place the game writes
is taken as its own (`Moved.SetLocal`, compared at the next `Remember`; `OriginalX` moved with it), so
VR stopping puts buttons where Besiege now has them and the blocks keep Besiege's order.
`BESIEGEVR_TEST_ADVANCED=<seconds>` switches it twice in a level, as Besiege's key does.

**A block's card is upright, cropped to itself, and clear of its model.** The block bar's card
(`_PERSISTENT/BLOCKS/Tooltips (runtime)`) is placed by `VrFanUi.PlaceBlockTips` with its arrow on
the hovered block's top edge, upright: turned with the block on the arc, its rectangle (the
projected bounds) was half again the card. It is placed once a frame and every later render that
frame (the raised tip's own, at end of frame) reuses that place: placed afresh there it was drawn
up and left of its measured rectangle, and the tile cut its name off. A tip's tile is what it draws
to the pixel (`Settle`); other raised parts keep 64-pixel steps that never shrink for a second,
which gave a short name the long one's tile. Tips are the last panes (`VrRig.TipsLast`): the plugin
submits layers in pane order, and the hovered button and the model (lift 4, 2 buttons square about
the button, where it stays) covered the arrow's tip and the card's bottom line. Tips also stand
2 cm off their menu, in front of the hovered button (0.75 cm) and popups (1.5 cm), behind the
model (3 cm): on the G2 the hovered icon still hid the arrow's tip at the same depth. `BESIEGEVR_TRACE_HOVER=blocks` logs the bar's block buttons and
each raised part's content and tile. The skin picker's own tips (a skin's name, `Tooltip` under each
skin button) are left out of its rectangle and rise in front of it as `BottomBar` tips, noted where
drawn with the picker: measured in, the panel grew and moved whenever one showed.

**Tips Besiege puts off the screen are moved onto it for their own render.** The level editor's
window is at the left edge and its tips open leftwards: "RESET ROTATION" started 120 px off
screen. `Raised.Shift` moves the tip through the orthographic HUD camera for the raised render and
back (`VrRig.ShiftKept`). Every raised part is clipped to the window (`AddRaised`): the settings
fold-out reached 140 px above it, and its picture and the pointer's mapping disagreed by that
much (the tip of the row below showed).

**Buttons Besiege grows on hover are measured at rest.** `ScaleOnMouseOver` scales the hovered
button by 1.4; measured grown, the title's options and mod list changed size as the pointer
crossed them. `VrPanes.MeshRect` shrinks such a renderer's bounds about its pivot by rest / now
(`startScale`, private) and touches no transform: scaling them back for the measure, mid-frame,
crashed the player in Unity's transform code during the level editor's load. The title's corner
menus (children of `HUD Cam`) keep room for each button grown by its own `sizeScaler` (`roomFor`):
their hovered button is drawn in the menu's picture, and MODS, the leftmost, grown 1.1 times, was cut
off on the left.

**Masked lists are clipped to their mask.** The mod list's rows draw with `Custom/Stencil/*`
shaders under a `Custom/Stencil/Mask` renderer; their bounds run far below the window. Renderers
with a stencil shader count only inside the union of the mask renderers, so the window keeps its
size as the list scrolls. `VrDragScroll` scrolls any `UIScrollbar` list, and any of Besiege's
`Scrollbar` lists (the skin pack window's blocks), by pressing and dragging in it (12 px before it
counts as a drag, the rows' colliders muted until two frames after release so nothing in them
toggles). A press on a value box is the ruler's (`VrValueDrag.Pressed`) and never scrolls: in the
level editor's modify window the rows scrolled while a value was dragged, the hand's drift up or down
passing 12 px before its sideways travel did. A `Scrollbar` moves its list only for the mouse wheel and drags its handle through its
`camUsed`, Main Camera, which the world pointer holds down the controller ray: the handle went to an
end and the list could not be dragged. The mod maps the mouse through the camera that draws the
list (`VrPanes.CameraFor`), and a press on the bar itself drags the handle, its place set again in
`Camera.onPreCull` over Besiege's own drag (switched off instead, the `Scrollbar` sent the list back
to its top when switched on again). A `UIScrollbar` list that fits its window (`VrDragScroll.Range` at or
under 0) is never dragged, as Besiege's own wheel never scrolls it (`UIScrollbar.Update` returns while
`contentSize` is under the mask's height): dragged, the level editor's modify window for a hut slid
down and showed an empty band above its rows.

**Important windows' corner crosses are one size** (`VrCloseButtons`), the title's mod list's and
options' (about 3 cm in the headset). The plugin shows important windows at twice the mod list's scale
but no wider than about 70 degrees, so a cross's size depends on its window's width: each window's
cross is grown by a factor of its own (`meshFactors`), measured from pane dumps as the cross's share of
its window's width. Level settings' visible cross is a red "X" TextMesh (`Cancel`) with no collider (its
`QUIT WINDOW ICON` stays off; a click there reached the window's backdrop, `bg`, a
`DisableObjectOnClick`), so it neither grew nor rose on hover. The mod makes it a button
(`MakeButton`): a `BoxCollider` round its text, Besiege's own `ScaleOnMouseOver`, and `VrClickThrough`,
which hands its click to the backdrop's `OnClickReleased`; all destroyed when VR stops. The scaler is
added with the cross switched off for the moment: its `Awake` reads `objToScale.localScale`, and on an
active object `AddComponent` runs it before `objToScale` can be set, so it threw, kept a zero rest
scale, and its `OnDisable` shrank the cross to nothing when the window closed. The file
browser's `X` text sits inside its `Close Button`, which is grown, so text inside a collider is not grown
again. A cross measured while the pointer is on it is Besiege's hover size, 1.4 times: the store
announcement's looked half again too large that way and was right at rest. Grown when a window opens
or closes (`menusChanged`), put back when VR stops.

**Each tip of a holder of tips rises alone, on a card of its own background's size.** The skin pack
window's tips (apply, set active, delete) are children of one `Tooltips`; raised as one tip, a new
tip and the one fading out came up in one picture, and the dark card padded round it showed in two
shades. `VrFanUi.Tooltips` goes into an object whose children are tips (`HoldsTips`), and the card
behind a tip with a background of its own is that background (`Raised.TipBg`, `VrRig.DrawBacking`).

**A click off the block bar's open skin list closes it.** In the game window the list lies over the
tools (the default skin over the info button), so a click the ray put on a tool pressed a skin; and
with the mouse inside the list's rectangle the mod took the list for the popup under the mouse and
sent every other bar collider away. The plugin sets bit 19 (`kFlagOnSkins`) while the pointing ray
is on `UpBottomBar_skins` or a part raised with it (`PaneTarget.popup`); with bit 18 and not 19
(`VrFanUi.RayOffSkins`) the list is no popup under the mouse, its colliders but the tab are sent
away, and a click closes it (`PrefabVisualUI.Close`). A press on its own block or the tab over it
closes it at the release instead: that is the picker's `openButton`, which opens it on release
(`Click`), and closed at the press the list came straight back. Besiege itself closes it only on a click that
no HUD part takes (`LateUpdate`: `!hudOccluding && !MouseOver()`). `BESIEGEVR_TEST_OFFSKINS` sets
`RayOffSkins` for a test that clicks a tool with XTest. The open list stands wholly above its block
in the headset, tab and all (`AnchorAt(..., clear)`): grown 3.2 times from the block's top edge, the
tab and the room under it covered the block's icon, which could hardly be clicked again to close it.

**The credits keep their speed.** `CreditsNewController` scrolls with `Translate` in `Space.Self`,
world units: on the overlay canvas one a pixel, on the camera canvas the mod makes of it about a
hundredth, and the credits ran by in a second. While its canvas is converted, its `scrollSpeed` is
scaled by the canvas's world units per pixel (`VrPanel.KeepScrollSpeed`), put back with the canvas.
The credits are one window ("Credits"), not header, names and footer apart.

**The title's sky is round the player** (`VrStars`, in VrTitleFx). Besiege's starfield is a picture
behind the planets, a wall in the headset; it and the glows behind the planets (`STARS BG`,
`Bg GlowPlanet*`), and the smoke behind the main planet (`MAIN/Smoke`, material `MenuSmoke`), are hidden (`HideBackdrop`). A mesh of 2600 additive star quads, each at 45-100 %
of the radius, and a few faint tinted clouds on a sphere about the title's eye anchor
(`VrRig.TitleEye`, 40 m at the title's scale or within the far plane) is drawn by the title camera
on the planets' layer, with three comets (a dynamic mesh, heads on great circles with fading
trails, 6-20 s apart); all destroyed when the title is left. The expansions' worlds
(`Mover/SANDBOXES`) come `titleSandboxesCloser` metres nearer, like the orbit ring.

**A world's islands are seen level, and turn with the right stick.** In `LevelSelect*` the camera
looks down 28°; taken whole, the islands tilted forward. The view there is the mod's own, fixed a
second after the islands are entered (`VrRig.IslandView`): the middle of the island's levels
(`LoadALevel`s) at the height Besiege's camera line meets, Besiege's view direction and scale then.
`TitleAnchor` stands the eye back from that middle at the title's distance, yaw only, turned about it
by `islandYaw` (right stick sideways) and brought nearer or further by `islandZoom` (right stick up
and down, 0.3-2.5). Besiege zooms its own camera towards the mouse, which is the pointer's pixel
anywhere: followed, the view slid sideways on every island but Ipsilon. Yaw, zoom and the walk
(left stick) are reset whenever a world is entered. The isle's name (`Title_KingdomName`) takes the
logo's place and scale every frame, and a level's name and objectives (`Title_<LEVEL>_TT`) stand
just below it (`placeByLogo`): on the islands the name stands `kIslandNameRise` (0.1 m) above eye
height, the back arrow left of it and the counts (`Title_OBJECTIVES`) right, facing the origin.
They have no dark card when they rise on hover (`VrRig.Backed`). On the title the same goes for what an island or planet under the
pointer is (`HUD Cam/TOOLTIPS/<NAME> TOOLTIP`, shown ones have renderers on), as
`Title_<NAME> TOOLTIP_TT`, below the whole logo. The star field is not made there (it floated over
the sea), and the back arrow (`Title_BackArrow`, 81 px) is three times the size.
The sea (`Floor`, about a kilometre across) ended well below the horizon in the level view: a copy
twelve times as wide lies just under it (`VrTitleFx.ExtendSea`) and the eyes' far plane reaches
its edge (`SeaReach`). Krolmar's camera carries a grey `FOG SPHERE` and a `Hidden/FogVolume`, both
beyond the game's far plane; inside the far plane they filled the sky bright cyan, so they are
hidden there. Krolmar's island texts have a translucent grey background (up to 0.26 bright),
which soft keying made a card (and the black key of their hovered copies an opaque one): the world's
name, the back arrow, the counts and the levels' names, and their hovered copies, are keyed from 0.28
on every island (key 7, `islandText` in `backend_unity_gl.cpp`).
The sea's far edge is softened by a haze ring (`VrTitleFx.HorizonHaze`, destroyed with the rest): a flat
vertex-coloured mesh (`Sprites/Default`, queue 3500) 8 m over the sea, its alpha rising from 0 at 0.25 island
widths from the middle to 1 at 0.8 of `SeaReach`, in the sky's colour (`HazeSky`, measured from the eyes: the
same in all four worlds, not the camera's background colour). Unity fog was tried first: the water's shader
takes none. The ramp is by angle, not distance (`1 - inner / r`, rings spaced geometrically): from 50 m up
the whole sea lies within 3 degrees of the horizon, and a linear ramp showed as a few pixels. A wall of the same haze at 0.95 of `SeaReach` (0.16 of its radius high, fading upwards) reaches it
into the sky. The islands are not under it.
A level takes the mouse only on its island's flat top (a MeshCollider under its Rigidbody); from
the headset's lower view, rays through its buildings passed over that and picked the island
behind. Each `LoadALevel` gets one trigger `BoxCollider` (`LevelHitBoxes`): as wide as its
island's top, from a little below that top (the rim of the rock pillar) up to the highest mesh
standing on it (not sea or sky planes, not particles). Boxes round each mesh on it, and before
that one round the island, its pillar and everything near it, reached over the levels behind and
took their clicks. From the default eye 16/16, 18/19, 10/10 and 9/10 levels are reachable
(`BESIEGEVR_TRACE_HOVER` logs it per level); the two that are not stand wholly behind a higher
island and are not seen either. Unity's mouse events cast only to the far plane (the property),
so while the world pointer holds the title camera its far plane reaches the eye's
(`VrRig.TitleFar`). The box is under the level's Rigidbody, so Unity's mouse events still go to the level
(`queriesHitTriggers` is on); destroyed with the title effects. `BESIEGEVR_AIM_AT=<object>` aims
the world pointer from the head at an object and logs what the ray and Unity's own mouse events
(`SendMouseEvents.m_LastHit`) hit; park the mouse on the pointer pixel it logs. The left stick
walks over the islands as in a level (`walked`, added to the title anchor and every held camera's).
Besiege lights a level on hover only while uGUI holds no pointer (`HighlightOnMouseOver` →
`UIMask.InsideMask` → `EventSystem.IsPointerOverGameObject`), and uGUI looks again only when the
mouse moves. The pointer pixel is the same on the title and the islands, and the plugin moved the
mouse only to a new pixel: no level lit or took a click until the ray crossed the back arrow and came
back. After any stretch without input (a load) and whenever a hand starts driving, the plugin holds
the world pointer a pixel off for 12 display frames (`nudge` in `controllers.cpp`). `IslandPickCheck`
logs, once a scene, a ray on a level that Unity's mouse events miss or uGUI holds.
On the title the expansions (`Mover/MAIN/DLCS/SPACE DLC`, `WATER DLC`: spheres at their origin,
the water world drawn metres off it) get a box round what they draw, and the multiverse's black
hole a cube on the hole as large as the sandboxes' statue's collider (`TitleHitBoxes`). The
planet stays where it is and only turns; the sandboxes' statue, the black hole (its statue
following), the Broken Beyond and the Splintered Sea circle it (`PlaceExpansions`), each on an orbit
of its own, roughly level (5-15° tilts about different nodes, eccentricities 0.01-0.055, the planet at
a focus), starting at the bearing Besiege's flat title has it at, packed outwards by the worlds' drawn
sizes so no two cross (0.05 radii between them), the innermost a quarter radius clear of the drawn
planet (its towers reach 1.4 radii) and the black hole never innermost: its statue stands beside it,
its middle at the hole's edge, and its reach counts as the hole's (`SetUpOrbits` logs them, about 6.5
planet radii in all; at 10 the planet stood too far off),
6° a second innermost and slower outwards (Kepler). The orbits' frame turns with the planet
(`planet.rotation` since setup, `planetRest`; a Quaternion field never assigned is (0,0,0,0), which
left the frame still while the planet turned), so the right stick turns the whole system. The stick
sets the bodies' `angularVelocity` (a transform set directly is mostly put back by the interpolated
body), and a body turns about its centre of mass, which on the planet lay off its middle: it swung
towards the player and back as the stick tipped it. So the planet's `centerOfMass` is put at its drawn
middle (`HoldCentre`, put back with the title effects). The title's eye stands
back at least 1.1 times the outermost orbit (`OrbitReach`) so nothing circles through the head. The planet is the non-kinematic `PlanetRotateMouse`
under MAIN, found by that type (`MAIN/Planet collider` by name was null). The title's depth
(`UpdateTitleDepth`) is the planet's: its middle's distance less its radius whenever the rays meet its
collider. The nearest hit of every collider brought the planet nearer and sent it back as worlds and
their hit boxes crossed in front; the nearest hit on the planet alone changed with its hills and
towers as the stick turned it, and the whole title changed size. The title's eye moves sideways onto the world in view (`VrTitleFx.FocusPoint`: the
nearest swung-in expansion or sandbox world, else the planet; `VrRig.titleShift`, eased), so it
stands straight ahead under the logo. The black hole is three quads at different depths that
`LookAtCamera` turns to its own camera, so from the headset's side they were three planes: for the
eyes' render it is turned to the head (`FaceHead`, +Z at it) and put back after (`UnfaceHead`).
It is found by its `LookAtCamera`: `GameObject.Find("black hole 3")` gave null. Looked for once a scene
by `VrRig.SceneLoads`, not the scene's number: back from the multiverse the title has the same number,
and its disc stayed turned to Besiege's camera. The Broken Beyond's sun (`SPACE DLC/Sun`) has two `LookAtCamera` quads, its glow 0.8 units
behind the sun along the flat camera and a rim at its middle; seen from the headset the glow stood off
the sun. For the eyes' render each stands on the line from the head through the sun, as far behind it
as it was along the title camera, facing the head (`FaceSun`, put back with `UnfaceHead`).
Either expansion may be missing (Besiege destroys a world not owned, `DestroyOnMissingDlc`): the orbits
are set up with whatever is left, and every lookup of an expansion, the sun or the black hole is
null-safe and done once a scene. `BESIEGEVR_TEST_NODLC` removes both expansions on the title.
**The expansions' islands are seen as the other worlds'.** `LevelSelectWater` (Splintered Sea) and
`LevelSelectSpace` (Broken Beyond) have a perspective camera (`CamRotate/Main Camera`), so the mod took
them for levels: the player stood life size at Besiege's camera, 140 m off, and the world pointer set the
main camera's mask to 0, so Unity's mouse events (a level's only click) hit nothing. While
`VrRig.DlcIslands()` (those two scenes by name, no title camera, not loading: from an island into a level
the old scene's name came with the level's camera for a moment, and set up the islands' sea and view on
the level, which crashed the game in about one load in three) `VrRig.DlcIslandAnchor` gives them the islands' view (the levels'
middle on Besiege's line of view, level, `titleDistance` back, stick turn and zoom, walk), scaled so the
farthest level is `DlcSpread` (0.65 m) from the middle: framed as Besiege's camera frames them they spread
1 m and more, the other worlds 0.34-0.72 m. The pointer keeps the masks there, `VrTitleFx.Update(..., islandsCam)`
gives them the hit boxes, sea and haze, and the HUD Cam's menus are reported as on the title (`Title_`
names). The Broken Beyond's name is `KingdomName (1)` beside an inactive `KingdomName`; any
`KingdomName…` is reported as `Title_KingdomName`, which the plugin places.

**A black sheep floats behind the player on the title** (`VrBlackSheep`): opposite the logo through the
head, 3 m out at eye height, 1.1 m long, bobbing and turning slowly. It is Besiege's own sheep
(`SheepV2`, a level prefab already in memory at the title: `sheep/Vis`, `SheepBody`) with its
texture's wool painted black: the texture is not readable, so it is copied through a RenderTexture and
its light unsaturated pixels darkened. On the planet's layer, destroyed with the title effects, never on
the islands. `BESIEGEVR_TEST_SHEEP=front` puts it in front, for a test with a still head.

**The mod updates itself from GitHub releases** (`VrUpdate`). At start, unless `checkUpdates` is
off, it asks the GitHub API for the latest release; a tag above `VrVersion.Current` carrying the
release archive (an uncompressed tar laid out as the game folder: the game's Mono has no zlib) is
offered in a title window in Besiege's style. Update writes each file beside its target and renames
it over (rename(2)), so the running game keeps the files it has mapped and goes on with the version
it started with; the next start loads the new one. A copy over a mapped library would crash the game.
Installs whose files are links (tools/install.sh) are not touched. `tools/try-update.sh` packs the tree
and writes `update-trial.txt` in the config folder (`BESIEGEVR_UPDATE_FILE`, `BESIEGEVR_UPDATE_DIR`
lines, read once and deleted): the next start offers it as v9.9.9 and installs into a scratch folder,
so a player-style update is seen in the real game without touching it. The request goes through the plugin's libcurl (`fetch.cpp`): Unity 5.4's TLS
cannot reach GitHub, and the game exports `Curl_*` symbols of its own, so libcurl is opened with
`RTLD_DEEPBIND`. Its thread is detached: a joinable `std::thread` left in a global calls
`std::terminate` when the process exits, and the game aborted on every quit after an update check.

**VR starts facing the play space's forward.** The world's anchor (`Recenter(true)`, the first one)
takes the play space's yaw, not the head's: the plugin places the title's logo straight ahead of the
play space, and from the head's heading at start the planet stood to the left or right of it until
SteamVR was recentred (which resets the play space to the head, and the mod recentres with it). Later
recentres (`F1`, SteamVR's) still take the head's heading.

**The mod's options are a tab of Besiege's options window** (`VrOptionsTab`). `MainOptionsMenu`
builds its pages from data, so a copy of the CONTROLS tab button and a fifth entry in its private
`tabData` give the mod's settings Besiege's own sliders and arrows (`mod` options show their plain
name). Saved to settings.txt half a second after the last change.

**The view is free of Besiege's camera until a middle click** (`VrRig.FreeView`). Two seconds after a
level settles the player stands where the camera stood then and follows nothing, the machine
included; the right stick sideways turns the player about the head (`TurnInPlace`, stick left turns
left: with nothing to orbit). A middle click ties the view to Besiege's camera again, which then
follows what was clicked, and the stick orbits as below; the recentre hold (`F1`) frees it again at
the start view. Tied always, the player was carried along by every machine.

**Sound is heard from the head** (`VrHearing`). Besiege's `AudioListener` is on the main camera, with an
`AudioReverbZone` (a "User" preset); with the view free, or walked off the camera, the level sounded from
wherever the camera was. In a level the game's listener is switched off and the mod's own, on
`BesiegeVR_Ear` kept at the head every frame, hears, with every value of the camera's reverb zone copied
(on as the game's is). On the title and when VR stops the game's listener is back. Another mod's filter
that follows the active listener (MusicMod's `BandLimiter`) follows the ear.

**The right stick orbits the camera (while the view is tied to it); its click is a middle click.** Right stick sideways (flag 32,
offset 204) turns `MouseOrbit.x` 90° a second, the stick's way round (pushed left, the view turns left: `orbit.x -=`; the other sign felt backwards). Up and down (offset 208) moves the player
straight up and down at the walk's speed (`VrRig.Rise`, `walked.y`), so recentring, a new scene and a
middle click undo it like the walk; Besiege's camera is untouched. Up and down was the mouse wheel
(Besiege's zoom); the plugin now sends the wheel only with a ray on a menu, to scroll it. Turning
`MouseOrbit.y` raised the player over the machine round an orbit, and tilting the view about the
head was tried too; neither was what players wanted. Pressing the stick is the middle mouse button,
which in Besiege centres the camera on what the pointer is on (`MouseOrbit.GetTarget` on release:
the orbit's centre moves to the hit point, the distance stays). It is sent as a tap of 6 display
frames however long the stick is held (`Tap`, `kTapFrames`): Besiege drops the focus when the button
is held past 0.3 s (`maxFocusTime`) or the cursor travels 200 px. Held 1.5 s (`kRecenterSeconds`) the right stick taps `F1` as well
(the middle click went out at the press): from 0.3 s the time knob's dial counts it down ("1.2 s",
"RECENTER" over "VIEW", centred; offset 276, `VrTimeArcs.Recenter`), and it goes at the reset or when the stick is
let go. The other hand's stick click does nothing (it tapped `F1`, which the held right stick
does as well). Its OpenXR action is `focus-recenter`.
The walk, the mod's own, would keep the player off that camera, so a middle click or `F1` eases it
back to nothing (`ReturnOnFocus`). On the title both axes turn the
planet, and with it every orbit, as a right-button drag does (`PlanetRotateMouse`'s Rigidbodies:
sideways about the camera's up, up/down about its right; the plugin sends y at offset 208; their
own drag stops them; `BESIEGEVR_TEST_STICK=x,y` holds the stick); on the islands it turns the view (`islandYaw`).

**Small buttons in a corner of a bigger one take the whole corner** (`VrSubButtons`). Set on ground
and reset rotation sit in the top left of the machine's move and turn tools, the level editor's reset
rotation and edit grid in a corner of its turn and grid buttons: a fifth of the tile, hard to hit with
a ray. Each gets a second `BoxCollider` on its own object, from its box out to that corner of the big
button's (`ButtonCollider` still finds its first one, so tiles and raised parts keep their size); Unity's
mouse events go to the object whose collider is hit. Found among the HUD's colliders: a button whose
middle is off the middle of a parent's or sibling's box on both axes and which is at most a quarter of
it; not in bars (more than twice as long as high: the level editor's close cross in its title bar).
A sibling is measured with its `ScaleOnMouseOver` at rest, the fan's moved colliders by their game
centres (`VrFanUi.GameCentre`). The log names each with what a ray through the far corner meets;
`BESIEGEVR_TRACE_SUB=1` logs why other pairs are not taken. Destroyed when VR stops.

**While the machine simulates, its keys are a menu** (`VrKeyMenu`, pane `MachineKeys`). Every key
mapped on the machine's blocks (`BlockBehaviour.KeyList`, emulator and ignored keys left out), each
once, in rows of six, as Besiege's own key cap: a copy of the block mapper's `KeySelectorExtender`
(found with `Resources.FindObjectsOfTypeAll`, once a scene; the mapper's caps are kept inactive, so
each copy is activated), its `myKey` set and its `UpdateVisual` run, so numpad keys, arrows and
mouse buttons look as in the mapper; then its behaviours are switched off and its colliders removed.
Sized by the cap's own renderer: with every part in, an arrow's cap measured far wider and shrank
to a dot. A `VrKeyCap` collider of the mod's own takes Unity's mouse events: down presses the key
in the game (`VrGameKeys.Set`, through the loader), up or the button let go releases it. Made a HUD
child on the buttons' layer (13; `TopBar`'s own object is on 0, which no camera draws), so VrPanes
reports it and the plugin places it like any menu, handles and docking included. It is sent
see-through like the fanned bars (`SeeThrough`, black is clear, no card or blur behind it), and each
key looks like a bar's button: the cap's own red (its texture, "Icon Sprite", drawn by the cap, its
`Background` child) and its `Shadow` are switched off and the bars' rounded tile (the play button's
`BG` material, `VrFanUi.RoundedRect`) stands behind the key's symbol, swapped for Besiege's red
(`Sprites/Default`) while the key is held, from the menu or the keyboard (`Input.GetKey`). Nothing grows
on hover or press: a cap scaled up changed the menu's measured rectangle, and the menu moved and
changed size under the pointer. A controller input's key (`VrPad`) shows that input's picture
instead of its text, as bound now (`VrBindings.PadIcon`, `MakeIcon`; a stick's direction with one arrow),
the letter in Besiege's font from a HUD text (the caps draw through DynamicText, no TextMesh).
`BESIEGEVR_TEST_KEYMENU=Keypad4,UpArrow,...` shows those keys instead.

**Besiege's intersection warning is held in the view where the time dial shows** (`INTERSECT_WARNING`,
`viewFixed` in the plugin: VIEW space, 15° below the line of sight, 0.6 m; no handles, no clicks).
Besiege puts it beside the pointer (`IntersectWarning.WarningFromWorldPos`), and the pointer's pixel is near
the bottom of the window: the pane was clipped to a 16 px strip. While VR runs the mod moves it to the
middle of the window every frame it shows (`VrPanes.CentreWarning`, put back when VR stops if Besiege
has not placed it since) and measures it as its text and icon with one margin all round, as wide as
its dark card allows on every side (`WarningRect`; its arrow, which points at the block, is left out).
`BESIEGEVR_TEST_INTERSECT=<seconds>` shows the warning every second from then.

**God tools** (`VrGodTools`, `godTool` in settings.txt). Besiege VR (3R Games, Quest) has god tools of
its own (a god grab, a time freeze); these are the mod's. They are switched in Besiege's settings
fold-out, as a "VR GOD" group under Besiege's own GOD toggles (`VrGodButtons`): copies of the
INFINITE AMMO group (button, tooltip, icon) in a 2 × 2 grid under a copy of the GOD heading, the fold-out's
`BG` stretched down to hold them. Each copy's `ToggleGodModeButton` is replaced by `VrGodToggle`, a
subclass whose `IsRuleOn` is `godTool` being its tool and `ToggleRule` sets it (one at a time, as a
radio), so Besiege's own `UpdateVisual` draws it red or dark; the icons are the mod's own
(`BesiegeVR/Icons/god-<tool>.png`, white glyphs on clear, trimmed to the glyph, shown 1.56 times the template icon's size
(1.3 matched Besiege's glyphs; twice and 1.5 times that were too large, players settled on 1.2 times); a hover scaler's private `startScale` is grown with it, or it put the size back), else level objects' `LevelPrefab.icon` (a log, wind, an
asteroid or boulder, a torch). `VrPanes` takes them for buttons through the base type's
name. Made once a scene, destroyed, and the backing put back, when VR stops.
The fold-out reaches down over the block bar's backing (`BLOCK BUTTONS/MenuBG`, nearer the camera),
which took the clicks of the group's lower row: with the mouse on the fold-out every other bar
collider is sent away for the frame, as for a popup (`settingsShown`, `SendAwayBut`).
Swords (the tool's id stays `bats`): each controller holds a sword along its grip pose (OpenXR's
grip -Z, Unity's +Z after the handedness flip: out of the top of the fist), a kinematic Rigidbody
moved by `MovePosition`, so what it hits takes its speed. The sword is a copy of the level object
`Props/Sword` (Tolbrynd's giant stone sword, in memory in every level): `SWORD/Mesh` and its
materials, and the prefab's own three box colliders (blade, crossguard, grip; not the fourth, which
has a renderer), scaled to 1.6 m tip to pommel (`SwordLength`) and held 30 % of the way from the
crossguard (the widest box) to the pommel, the flat of the blade sideways. Its colliders are on
Ignore Raycast: it lies along the pointing ray, and the picking would stop on it. A sword is put in
the hand outright when made, shown again or after a jump of over 2 m: made at the world's origin,
where the starting block stands, and moved from there by `MovePosition`, it swept through the machine
and flung the starting block up. Without the prefab
it is the old rod (a capsule, a cylinder drawn). Wind: while the level simulates and the pointing trigger is
held in the world (the mouse on no menu), every Rigidbody in spheres along the ray (1.5 m wide, 40 m
on, times the world scale; a sphere cast misses what it starts inside) is pushed along it as an
acceleration, weaker with distance. It looks like the level editor's Wind object (`Virtual/Wind`):
dust with its look (`Obj/Particle System`'s material, colour and size, on a particle system of the mod's
own: a copy came with the object's prewarm, which Unity 5.4 cannot switch off from code, and filled the
whole wind the moment it started; stopped, its specks fly on in world space wherever the wind starts
next) blows from 0.4 m ahead of the hand along the
ray at 18 m/s (`WindSpeed`) to where the wind ends, in a cone widening to the wind's width, its own
velocity and force over life off and its tint brightened (Besiege's grey at alpha 0.29 was lost against
the sky), its specks 0.2 of the object's size and its tint grey at 0.32 (at 0.8 they were blobs before the eye, at
0.35 and 0.55 still heavier than the object's), 22 a second
(`WindDustRate`; 140 was a stream, the object's are sparse), each fading in over its first 30 % and out
over its last 40 % (`colorOverLifetime`). The wind ends at the first thing the ray
meets within its reach (`WindEnd`, a raycast each frame), and each new speck's lifetime is set so it dies
there. One copy of the object's group of three twirls (`HideOnPlay/Upright/Wind`, `WindTwirl` meshes,
`Particles/Additive + Fog`, scrolled by Besiege's `TextureScroll`; the group is 1.71 of its units long
along +Z) is stretched along the ray from the hand to that end, about 0.4 of the wind's width across
(`MakeRibbons`, `ShowRibbons`). Its meshes are copies whose vertex colours fade it (the shader multiplies
by them, at half brightness: whole, they were solid bright bands): a front leaves the hand at the dust's
speed when the trigger is pulled (`windHead`) and another follows it when it is let go (`windTail`, one
fade length, 4 m, behind the hand at first), each fading over 4 m, so the wind is seen to go out and to
stop. `BESIEGEVR_TRACE_WIND` logs the fronts ten times a second. Meteor: each pull of that trigger brings a rock in onto where the ray meets something: from
70-120 units off (25-155° to one side of the line from the target back to the player) and 130-170
up, falling on a parabola under a gravity of its own (no Unity gravity until it lands) that brings it
down in 2.7-3.5 s, about 70° steep; each drawn at random, with a first climb of -8 to 2 units a
second. At 35° from 220 units off it came in nearly level. Its way down is a see-through orange
dashed line (`MeteorPath`: dashes of two crossed quads 0.35 units wide, 4 on, 3 off, alpha 0.25) until
it lands. It looks like a level object's mesh,
copied (the Space DLC's `Asteroid`, without the DLC `BoulderBall`; instantiating the prefab brings level
scripts that expect a level's setup), and lands with Besiege's own god explosion
(`GodExplodeOnClick.Explodey`: force, effect, multiplayer message; the component sits inactive until
Besiege's explode-on-click is switched on, so `FindObjectOfType` finds none and
`Resources.FindObjectsOfTypeAll` is used, once a scene), setting fire round it. It burns on the way
down (`MeteorFire`): particle systems of the mod's own in world space with Besiege's particle materials,
found by name once a scene (`RocketFlame`, the rocket's alpha-blended flame: the Beacon's additive
`FireParticle` washed out white against the bright sky; `RocketTrail` smoke, faint at the rock and
thickening behind, or it hid the flames; `Spark 3001` embers), glowing veins (its mesh again at 1.01, UVs
remapped round it, a ridged-noise texture on `Particles/Additive`, throbbing through `_TintColor`) and a
`TrailRenderer` whose texture runs white-yellow, orange, red to nothing (Unity 5.4's trail has no colour
gradient; `Particles/Alpha Blended`). Its mass is 400: worked out as a solid iron ball against Besiege's
wooden blocks it came to 27, and players wanted the old, harder hit. It bounces a little (a
`PhysicMaterial`, bounciness 0.4, `Maximum`): it slid on after landing. Its Rigidbody is interpolated:
at a small time scale Besiege steps physics a few times a real second and the rock jumped along. Its
dashed line shows only ahead of it (`VrMeteorPath.TrimTo`: dashes passed fold away, the one it is in
starts at the rock, by its level travel over its level speed); whole, it ran on up through the smoke.
A meteor comes with every pull of the trigger, as fast as the player pulls (a quarter second apart was
too slow). Its emitters stop at the landing; 6 s later it cools to a plain rock (light, trail, emitters and
veins removed: `VrMeteor.Cool`) and stays in the level until the simulation stops (gone after 6 s, the
rocks vanished from under the machine). Sun: while the trigger
is held, a beam (two see-through tubes, `Sprites/Default`, and a light) comes straight down from
2500 units, as if from space (from one point in space it leant as it was aimed about, which players
did not want), fading upwards by vertex alpha (`BeamMesh`: rings spaced wider going up,
half at 20 units, nothing at the top; Unity's cylinder has vertices only at its ends) onto the point, onto the first thing under it, and ten times a second sets on fire what it
falls on (`FireTag.Ignite(1f)` on the hit body, as Krolmar's desert mirror beam does, `DesertMirror1`)
and sends `LaserHit` up the hit objects (the laser orb levels' melting enemies, `LaserHitAI`). That
mirror and the laser orbs are scene objects of their own levels, not usable elsewhere. The beam is
heard where it lands (`SunSound`): no laser is among Besiege's loaded clips (`vr tree audio` lists them),
so it is the starting block's `SourceCubeStatue_Hum` at 0.55 pitch, a deep power hum, under the
flamethrower's `Flamethrower_loop` at 0.8, started with its `Flamethrower_Ignite`, fading in and out over
0.2 s, through the flamethrower's mixer group (Besiege's "Blocks", so its volume options apply).
While the level simulates and the pointing ray is in the world, the meteor's and the sun's target is
marked (`Mark`): a ring with a cross in it, the size of what the tool sets on fire, orange or yellow,
pulsing, each of its vertices dropped onto the first surface straight below (a ray from above), so
it lies on hills, blocks and buildings; a piece whose ends differ much in height is left out, or it
stood up as a wall from the ground to a block. The meteors are on Ignore Raycast, or the marker's
rays and the next meteor's aim stopped on a rock still falling.
`BESIEGEVR_TEST_METEOR_NEAR=<k>` brings test meteors in from k times as near and high, so one crosses
an eye picture. `BESIEGEVR_TEST_GOD=wind|meteor|sun` uses that tool at the machine from 10 m (a meteor every 3 s, the
wind 5 s of every 8 so its fronts are seen);
`=bats` switches the swords on once the level simulates and logs the machine's first body's speed.

**The drag god tool's mark stands on what is held** (`VrDragMark`). Besiege's own god tool for dragging
bodies (`HUD/GOD TOOLS/GodHandTool`, `GodHandController`, `DragRigidbody`) shows a square on the body and a
dashed line to the pointer, HUD parts moved about the screen: in the headset they were a menu with handles.
While VR runs those renderers are off (so no pane is measured), and copies in Besiege's materials stand in the
world: the square at the joint's `connectedAnchor` on the held body, the line to `springBody`, where the ray
pulls it, sized by their distance from the head, on the handles' layer (23, over everything) and only while
the eyes render. The line has a material of its own: `DrawLineRender` rescales Besiege's every frame.

**The fanned toolbars' arc radius is a setting** (`fanRadius`, "Toolbar arc radius %", 50-300 %). It
scales both arcs' radius in `VrFanUi` (the block bar's after its minimum from `BottomArc`); larger is
flatter. Smaller arcs span more (`MaxArc / fanRadius`) but never past 170° (`FanArcLimit`), and the
top bar's radius never below its rows' depth plus two and a half tiles, or the inner rows wrapped onto
each other; the time-scale arc keeps the buttons' span (8-160°), or at 300 % it ran far past them.
The buttons turned only while drawn (info, more) are placed by their collider's game centre in their
own frame (`MoveTo`, `byOwnCentre`): measured by the collider where it is, which on frames without a
render is kept where it was drawn, turned, they moved back and forth by the turn's offset every frame,
the more the further the radius was from the default.

**Held handles follow the ray** (`VrGizmos.Drag`). Besiege drags its move, turn and scale handles in
`TransformTool.OnClickDrag` (LateUpdate), which returns unless the cursor moved a pixel; the pointer's
pixel stands still while the ray moves, so drags ran only on stray pixel moves, then all at once. Moving,
it meets the ray with a plane through the handle facing `Camera.main`'s transform, Besiege's camera, not
the ray: from the player, on the table above all, that plane lay almost along the ray and a small turn
of the hand threw the block far. Turning, the angle is the mouse's travel (`Mouse X/Y`), and the mouse
does not travel. So right after the pointer is aimed (end of frame), the held handle (found through
`SendMouseEvents.m_MouseDownHit`, no scene search) is dragged by the mod: moving with Besiege's camera
turned for the call to face along the ray as it was when the drag began, the grab's offset taken again on
that plane; turning by the angle the ray sweeps round the ring about the handle's middle, added to the
tool's `deltaAngle`. Both follow the ray 1:1 (`DragGain` 1): damped to half the hand's turn, which
was tried against a far block thrown metres by a small turn of the wrist, it felt sluggish to players. The ring is met by the ray's point nearest the handle's middle, laid onto the
ring's plane (the ray's hit on that plane ran off with the ring seen edge-on), and a ray passing
within a third of the grab's radius of the middle is ignored (the angle spun there). Its `lastMove` is set off the cursor so the call runs; Besiege's own call then
returns. The same `TransformTool` drives the level editor's handles (`Entity*Tool`). Mirroring is a
click (`UseDragTool` false), no drag.

**Popups on the bars are shown 1.6 times their size** (`kPopupScale`, `targets()` in `xr_core.cpp`;
the Paint tool's open skin list and the block bar's skin picker twice that, flag 32, `Raised.Big`,
their anchor worked out for 3.2):
a tool's options, symmetry, the skins panel; grown from the middle of the opening tool's edge that
faces them (`VrFanUi.AnchorAt`, sent as `,ax,ay` after the flags) and centred across on that tool:
grown from their own bottom edge, symmetry's stood off its tool (its rectangle takes in a hidden square
behind the tool), and Besiege has it off to one side. Grown from a corner they went sideways. What
rises inside one (its hovered toggle, its tips: wholly inside and under half its area) goes with it,
nothing else: hovered tools whose middle fell in a popup's rectangle moved and grew. The ray maps
through the target's width, so clicks land where they are drawn. A tool's options (translate, rotate,
symmetry, the skin list) stand wholly above the tool, their bottom edge on its top: `AnchorAt(..., clear)`
sends the anchor that, grown from, puts it there; grown from the tool's edge they kept their gap or
overlap in the game, 1.6 times over. A selected
look drawn inside a button's own backing (the skins tool's `BG/Active`, red) is the rounded tile's
look (`VrFanUi.ShownInside`): drawn deeper than the tile, it was hidden behind it.

**The right grip deletes in the world.** Pointing into the world, the right grip holds `Delete`
(`HeldKeys deleteKeys`), Besiege's delete key for blocks and level objects, which keeps deleting
while held; on a menu it is still a right click.

**Gizmos are sized for the headset.** Besiege's move, rotate and scale handles
(`ScaleRelativeToCamera`) scale themselves each LateUpdate by their distance from `Camera.main`'s
plane and its field of view, and that camera is not where the eyes are: they came out far too
large. `VrGizmos` rescales them at end of frame from the headset eye's plane (`initialScale`,
private, times `gizmoScale`). They are drawn by `Main Camera/3D Hud Cam` (layer 23, clear
Nothing); the main camera is deferred, so its depth never reached the back buffer on the monitor
either, but in an eye texture it did and hid the handles inside blocks: that camera clears depth
for its eye render. Players' name labels (`PlayerLabel`, multiplayer and the level editor) are turned
there too: Besiege squares each to `MouseOrbit`'s camera every LateUpdate, and from the headset they
stood at a slant; at end of frame each is turned about the vertical only, upright, to face the head.
Size and everything else stay Besiege's (their `ScaleRelativeToCamera`, if any, is left out of the
rescale). `PlayerLabelManager` makes all its labels (a pool of 50) at Awake and only switches them
on, so the pool is taken whole, inactive ones too, from the template's parent: found by the scan of
active labels every 4 s, the player's own label stood at a slant for seconds after Play. Tested in the
level editor (LAN host); not in a game with other players yet.

**The game's pixels are not the window's.** A resolution below the screen's, fullscreen, is
stretched over the whole window: X events land in window pixels, Unity's mouse is in game pixels
(`Screen.width`). The plugin's pointer injection (`X11Input::moveTo`, `pointer`) scales between
the two with the window's size and the layout's `winW`/`winH` (`Input::gameSize`); the captured
frame is already the game's size. Before that, every click landed off by the ratio.

**The level's opening title has a rounded card.** `LevelTitle` (Besiege's `DisplayLevelTitle`)
has no background; the translucent floor every menu gets is its card, cut to round corners in the
plugin (`roundCorners`, `roundedMenu`) and left out of the menu blur. Measured without its dust
particles and without zero-size renderers: its empty `r_title_3` is a point 2160 px above the
screen, and clipped it stretched the rectangle to the top.

**Besiege's win screen is split: flags at the view's edges, the rest a compact panel; confetti.** It is
`HUD/ZONE COMPLETE` (`WinScreen`, up while `Visible`), drawn over the whole screen, so the
whole-screen rule dropped it and a won level showed nothing in the headset. `VrPanes` reports three
panes: `WinFlagL` and `WinFlagR` (`FLAGS/LEFT`, `FLAGS/RIGHT`: the trumpets and flags, `AlignUI` at
the screen's edges), each with its own root and keyed see-through like the title's logo (`SoftKey`),
which the plugin holds in VIEW space 1.2 m out, up to 1 x 1.6 m, looked at only, turned in from the view's edge so that each one's outer end reaches 46 degrees (`kFlagEdge`, from its width)
(`viewFixed`, `winFlag`); and `WinScreen`, everything else (the congratulation, results, "Main menu",
"Next zone"), rooted at the win screen, a `fixedWindow` of at most 0.9 x 0.6 m with the level title's
rounded translucent card (`roundedMenu`) that opens in the middle of the view (`placeFixed`) and then
stays in space, its buttons taking the ray. The panel is measured and drawn without `FLAGS`
(`measureSkip`; every render but the flag panes' own hides `WinFlagParts`, whether or not those
panes are reported, and the panel is always drawn apart: cut from the shared picture it showed the
trumpets), without Besiege's backdrop (`BG`, anything larger than 0.8 of the
screen, material `DarkBG*`, the banners beside "SUCCESS!": `WinBackdrops`, hidden for the render)
and without parts Besiege keeps off the screen (the unused figures above it). "Main menu" and "Next zone"
(`returnToMenuGO`, `nextLevelGO`) are really moved every frame to sit centred under the rest of
the panel, centred on the screen, middles on one line, 360 px apart so they read as two (`TuckButtons`; colliders move with them, so the ray
hits what is drawn), and never below the screen: placed under a tall panel they fell off it and
showed nowhere. They are drawn twice as large, whole (`ScaleButtons`, set every frame from
Besiege's scale), and scale and place are put back when the screen closes or VR stops. They are
measured at rest (`CollectGrown`, `AtRest`) and the panel without them, joined at rest with room
for a hovered one: measured grown, the panel moved and changed size whenever the pointer crossed
a button. The hovered one is grown about its middle by 1.2, by Besiege's `ScaleOnMouseOver` where
that reaches all it draws ("Main menu"), else by the mod ("Next zone", whose text stays at rest
beside its growing arrow); both at once drew it 1.4 times larger. The panel is a window
(`VrPanes.IsWindow`): in the game window it lies over the fanned bars, whose colliders took the
pointer in its middle, and its hovered button is not raised (its arrow rose on a dark tile). Its tips
are (`VrFanUi.TipsOnly`): the challenge icons' (No damage, Vanilla; `Objectives/Tooltip (n)`) rise in
front of the panel as `WinScreen` tips; `CompactWin` moves them with their band, so they stay by their
icon, and never measures them, so the panel keeps its size.
That rectangle is big and covers the tools the bars keep while simulating, so a window's rectangle
mutes the bars only while no ray is on a bar: the plugin sets bit 18 of the pose answer's flags
(`kFlagOnBar`) while a ray is on `TopBar`, `BottomBar` or a part raised from them; without it the
tools could not be clicked once the win screen came up. The
panel's rectangle is the content joined with them and the stray-hiding leaves them be (`IsWinButton`). "Time taken" and "blocks
used" are drawn three times as large and the headers twice, each group enlarged as a whole about its own
middle (`EnlargeWinText`: texts through `characterSize`, anything else by scale; undone when the screen
closes or VR stops). Every frame the parts are put back where Besiege has them (`AtRest`; a place
Besiege wrote since is taken as its own) and moved from there; last frame's moves come off first, in
each part's own space (`UndoCompact`, `MovePart`): compared in world space while Besiege slid the
figures bar in, a move stayed and was taken for Besiege's place, and with the scale divided at every
close the figures shrank threefold a win until they showed nowhere. The gaps in the screen's layout are closed by moving its parts up under each other (`CompactWin`:
renderers sorted into four bands in Besiege's own order, the figures bar, the stamp, "Zone conquered",
then "SUCCESS!", which is the bottom bar's (`BOTTOM TRIUMPHANT`, with the buttons), not the stamp's;
the first 70 px below the screen's top, each next under the one above, each centred across the screen;
"time taken" and "blocks used" are two columns 220 px apart, each value centred 12 px under its label:
`AlignFigures`; Besiege has them on one line, and the figures bar counts its parts even above the
screen, where it slides in from), the card 56 px round it, and the flag panes both run from their
screen edge to the longer inner end, so they mirror each other. Rectangles are top-left: `ToRect` flips. `LogWin` logs the
buttons' state and every part of the panel with its rectangle every 4 s. `BESIEGEVR_TEST_WIN=<seconds>` wins the level for real: it clicks the play button (`PlayButton.OnClicked`;
`Play()` only swaps its icon) and then sets `WinCondition.currentObjsCompleted` to the objective count
every frame, so Besiege's own `WinCondition.Update` runs its win (stamp, figures, buttons); `Visible`
is forced on only if nothing came up in 20 s (layout only, nothing animates). When it comes up `VrConfetti` rains 900 paper quads
(one dynamic mesh, `Sprites/Default`, Default layer, drawn by the main camera into both eyes) round
the player for 8 s. `WinScreen` is looked up by the mod, in scenes with a `HUD`, every 3 s while
none: `SingleInstanceFindOnly<WinScreen>.Instance` searches the scene on every call while there is
none, 5 ms a frame on the islands.

**No periodic searches of the scene for script types.** `FindObjectsOfType` of a MonoBehaviour type
walks every script in the scene: 3-7 ms in a level, up to 30 ms on the islands. Done twice a second
(close buttons, window dragging, gizmos, scroll lists, the title's click effects) they made a hitch
every half second. They run when a window opens or closes (`VrRig.menusChanged`,
`WindowsSerial`), in a new scene, or every few seconds at most, and all through one search
(`VrSceneScan`: every active `MonoBehaviour` once, sorted by type): each type searched for on its own
costs the whole walk again, and ten of them stopped the game 50-75 ms at every window; the title's click effects only in
the 1.5 s after a click. Canvases (a native type, cheap) are searched once, in `VrPanes`, and
`VrPanel` takes that list. Type-name walks over a button's behaviours are cached per instance
(`VrPanes.HasButtonBehaviour`, `VrFanUi.TypeOf`).

**No garbage in per-frame paths.** Unity 5.4's Mono collects stop-the-world, 10-15 ms a time
(the `spike:` log): at 0.4 MB a frame of the mod's garbage that was a hitch more than once a
second. Unity's `name` makes a new string on every read: read it through `VrName.Of` (kept per
instance, forgotten every 4 s and in each new scene). Loop over a transform's children with
`GetChild`, not `foreach` (an enumerator object each time); fill kept lists with
`GetComponentsInChildren(bool, List)`; build log strings only once they will be logged. The block
bar's search field and skin picker are kept once found (`VrFanUi.FindKept`), not looked up by
name through every block twice a frame. `BESIEGEVR_PROFILE=alloc` shows each section's kilobytes.

**Controllers vibrate by what happens** (`VrHaptics`, `vibration` in settings.txt 0-1, "Controller
vibration %" in the VR MOD tab). One OpenXR output action, `vibration`, on both hands. The mod names the
event and sends amplitude, seconds, Hz and a delay (`bvr_haptic`); the plugin queues pulses per hand,
scales them by the strength (`hv=`) and never lets a weaker one cut a stronger one short. Ticks are what
the pointer passes over and the steps of knobs, rulers and handles (stronger at the ends and the normal
value), a firmer click is a press, a low thud something built, a sharp tick with a tail something erased,
two 60 Hz buzzes a refusal (the intersection warning, only within a second of a press: Besiege shows it as
a level comes up too), rising and falling pairs a run's start and stop, a rumble or hum a held god tool.
What concerns the plugin's own controls (handles, docking, the pin, the knob taken, the recentre
countdown) it plays itself, with no game frame between. Blocks and level objects are counted, not hooked
(`Machine.DisplayBlockCount`; `BuildingBlocks` copies the whole list at each read), and count only within
half a second of a trigger or Delete, so a loading machine is not felt. A run's end in the level editor
raises Besiege's loading flags for a moment: the start and stop pulses look at the scene only. A binding a
player saved in SteamVR before the action existed has no output bound to it: haptics must be added in the
binding screen, or the default binding chosen again.

**The actions' names say what each control does.** SteamVR's binding screen and its "show bindings on
controller" write the action *name* by each input, not its `localizedActionName` (SteamVR 2.19; the
labels changed and the screen did not). So the names say what each control does, short (sentences of 30-45 characters
were too long for the callouts), in OpenXR's `a-z0-9-_.` (no spaces or capitals: dashes stand for spaces).
Where the hands' jobs differ each hand has an action of its own (`makePair`, `lefts`, `forHand`): one
action bound to both hands showed the same name on B and Y. Which hand points is read from settings.txt
when the actions are made (`pointing`), so the names follow the player's hands; left-handed mode switched
during a headset session swaps the jobs at once and the names and the pointing hand's own buttons at the
next session. Pointing hand / other hand: trigger `click` / `grab-menu`, grip `delete` / `timescale`,
stick `turn-rise` / `walk`, B (Y) `rotate-object` / `hold-size-zoom`, A (X) `simulation` /
`machine-key-x`, stick click `focus-recenter` / `machine-key-stick` (the other hand's two have no job of
the mod's and are bound only so a machine can take them, `VrPad`; with no action they reached neither
SteamVR's callouts nor the game); both: menu `menu`, poses `pointer`, `hand`.
SteamVR's callouts are one still picture per binding, so a combination cannot change them while a button
is held; it is written into the names (`hold-size-zoom`). The localized names are sentences for runtimes
that show them, and no two may be alike: the runtime refuses the second action
(`XR_ERROR_LOCALIZED_NAME_DUPLICATED`) and with it every profile that names it. They were `click`,
`right_click`, `move`, `simulate`, `rotate`, `close`, `arrange`, `aim`, `grip` until 2026-12-17, then
long sentences and short shared names for a day; renaming dropped the actions from every binding players
had saved in SteamVR, which then goes back to the suggested ones (on the G2 the menu button must be bound
again, below). Rename again only for as good a reason. The WMR controller's trackpad
click is simulate (it has no face buttons).

**Controllers bind through every common profile.** `controllers.cpp` suggests the same actions for
Index, Touch, Vive, WMR, the simple controller and, behind their extensions when the runtime offers
them (`Controllers::profileExtensions`), HP, Vive Cosmos, Vive Focus 3, Pico 4, Quest Pro and Touch
Plus (one ABXY table). SteamVR maps any other controller onto one of them and its binding screen
rebinds the actions; the mod's own `keys.txt` is for the keyboard only.

## Testing

[docs/TESTING.md](docs/TESTING.md): Monado's simulated headset, started through the launch
script with `BESIEGEVR_RUNTIME`. Check things with `tools/testgame.sh` (section 0): one game kept
running, started straight in the level editor or a level (Besiege's `+dedicated 3 +leveleditor_only`,
`+load_scene`), Workshop mods skipped (`BESIEGEVR_TEST_NOWORKSHOP`, a loader patch of
`WorkshopModSource.GetMods`), driven by commands, pictures read as pane dumps or one halved eye. A
restart for each check cost a minute or more.

**Box selection is a pyramid from the hand** (`VrBoxSelect`). Besiege's box selection
(`SelectionTool.ProcessDragSelecting`) is a rectangle on the screen that starts once the cursor
travels `Screen.height / 80` with the button down; the world pointer's pixel stands still, so it
never starts in VR. Pulling the pointing trigger in the world and sweeping the ray opens a box once
the ray has turned 1.5°: everything whose centre (`ISelectable.GetCenter`; blocks from
`Machine.Active().BuildingBlocks`, level objects from `ReferenceMaster.Selectables`, Besiege's own list
for its box, which held nothing in a level's machine) lies in the pyramid from where the hand
was at the press, between the press ray and the ray now (a rectangle on the plane a unit out along the
press ray, its frame level with the world), is selected live through the active tool
(`LevelEditor.Instance.selectionController` while the level is edited, `AddPiece.isEditingLevel`,
else `AdvancedBlockEditor.Instance.selectionController`; picked by `active`, the level editor's tool
was taken while a machine was built in its scene and refused every box): `Select(list, true, false, empty)` and
`Deselect(list, false)` as Besiege's own box calls them, for what comes in and goes out again.
Without Shift (the keyboard's; no controller holds it) the selection is cleared when the box opens,
with it added to. A press starts nothing where Besiege's own would not: on a menu, on a handle (`StatMaster.Mode`
translating, rotating, scaling), with `hudOccluding` or `gizmoOccluding`, unless the tool `CanDrag`,
or while simulating. Besiege's own rectangle (`Canvas_SelectionBox`) is no menu (`VrPanes.DuplicateTabs`): it floated
as a window with handles. The pyramid is drawn into the eyes (`Sprites/Default`, light blue, see-through), its edges
dashed white (thin crosses of two quads, dash and gap alike, 3 cm and 6 mm wide in the play space
near the hand and beyond that a fixed angle from it, 2.5 % and 0.5 % of the distance: at a fixed 5 cm
and 8 mm the far rectangle's edges were a few pixels thin and went unseen); the pattern never slides
along an edge: the edges from the hand count from the hand, the far rectangle's from the press ray's
corner in angle (so it keeps its place as that rectangle moves nearer or further), so sweeping larger
reveals dashes and smaller hides them, like an arm in a sleeve; Besiege's own rectangle is not dashed:
`SelectionBoxBg`, a sliced 16 px sprite with a solid 2 px border, white at 14 %), just past the farthest thing it holds (holding nothing, to what the press ray met, at most 5 m):
out to whatever the rays met, it reached ground 200 units off, inside the level's fog, unseen. An earlier version that added only what the
ray passed over did not work for players. `BESIEGEVR_TEST_BOX=<seconds>` sweeps a box at the machine
every 6 s, held 5 s, from 30 cm right of and below the head; in the level editor (opened straight from
the title with `BESIEGEVR_CLICK_ISLAND=LevelEditor`, no game hosted) it first adds three huts by the
machine (`LevelEditor.AddEntity(1002, …)`) and picks the level's move tool (`SetActiveTool`), so the
box is the level objects'.

**On the G2 through Oasis, SteamVR's generated binding misses the menu button.** The plugin suggests
`/input/menu/click` for `menu` on `hp/mixed_reality_controller`; SteamVR writes that into its generated
binding (`~/.local/share/Steam/config/openxr/steam.app.346010_hpmotioncontroller_<n>_binding.json`) as
`/user/hand/*/input/menu`, but the Oasis driver's controller has `/input/application_menu` and no
`/input/menu`, so the menu button did nothing. Changing those two paths to `application_menu` in that
file (or binding Close in SteamVR's binding screen) is the fix; SteamVR may write a new numbered file
when the suggested bindings change.


**Each controller's bindings stand beside it** (`VrBindings`, `showBindings`, "Show bindings on
controllers" in the VR MOD tab, on by default). Two HUD children, `VRBindings_L` and `VRBindings_R`
(`Title_` before them on the title, under `HUD Cam`), rows over black: the input as a small picture
(`VrBindingIcons`, drawn once from signed distances, white on clear: a ring with A, B, X or Y; a stick,
a trackpad, a trigger (a tall tab) or a grip (a wide tab) with L or R; a stick's or pad's push as two
rows, up and down and sideways (a stick: one ring, the pressed disc's size, with arrows outside it); its click with the middle filled and the letter dark; menu, system, view and the d-pad's arms), then its job in Besiege's font, both Besiege's
red while it is held (`Link.Pad`). The pictures are what the runtime has bound each action to on that
hand (`Controllers::bindings`, `xrEnumerateBoundSourcesForAction` every 2 s, bytes 288-315 of the pose
answer), so they follow any controller and any rebinding in SteamVR (which names the G2's grip
`/input/grip`, not OpenXR's `squeeze`: unknown, it showed as "?"; the paths are logged, `bound input
paths`); a row bound to nothing is not
listed (Index has no rotate button, Touch no right menu). Before the runtime has bound a profile
(Monado's simulated headset) the Touch layout stands in; `BESIEGEVR_TEST_BOUND=touch|hp|index|vive|wmr|frame|simple`
shows a profile's suggested layout instead. Only buttons with a job are
listed, and the jobs follow the state: on a menu the trigger clicks and the grip right-clicks, in the
world they select and delete, while simulating the trigger is the god tool, A reads STOP and B (rotate)
goes; the other hand's Y held turns the pointing stick's row into world size and zoom; free view turns,
a tied view orbits; the title and the islands keep only what works there. A button mapped on the
simulating machine (`VrKeyMenu.Keys` against `VrPad.Code`) adds "MACHINE KEY", or is listed for it
alone. Texts are set and the panel laid out again only when a row changes. The plugin (`handLabels`)
stands each 6 cm out from its controller's aim pose on the outer side (`handLabelPose`), at 0.3 mm a
pixel, facing the head, upright; rounded like the level title (`roundedMenu`), no handles, no hits,
never in panes.txt. Layers are submitted from a menu's saved state (`localPose(s)`), not its target's
pose: the panels must be read from the target (`handLabels` in the layer loop), or they stood still
in space where their state was; nor do they take a back side or push the settings fold-out from that
state. They stay over a modal window (the mod's packing and the plugin's staging let them through). SteamVR's own callouts are one still picture per binding and cannot follow any of
this.

**Controller inputs are machine keys** (`VrPad`). The plugin sends every hand's trigger, grip, face
buttons, stick click, menu and stick directions as raw bits (offset 280), read from the actions it
already has: a new OpenXR action would be unbound in a player's saved SteamVR binding. Each is a
`KeyCode` the game never sees from a real pad: `Joystick7Button0-19` (left 0-9, right 10-19; Besiege
reserves `Joystick8Button6-9` for the d-pad and 508/509 for the triggers), A/B/X/Y Besiege's own
`InputManager.Joystick.Face` codes so the mapper draws its face icons. They are held through the
loader's `Input.GetKey` patch like the other controller keys. Besiege's key mapper takes a key while a
cap is hovered through `InputManager.GetKeys`, which first asks `Input.anyKeyDown` (not patched), so on
a press `VrPad` calls the private static `InputManager.AddKey(KeyCode)` itself, while someone listens
(`KeyboardKeyPressed` not null), but never for the pointing hand's trigger and grip: they click. The
caps' text (`KeySelectorExtender.text`, a DynamicText in an assembly the mod does not reference, set
by reflection) is relabelled `LT`, `RU` and so on at end of frame, only when it differs; the caps are
found when a window opens or closes, and the machine keys menu's copies are added as made, and for
three frames after a key is handed to the mapper (`recheck`): Besiege shows it on a cap made for it,
which read "Joystick719" until a window opened. While a cap is hovered (`VrPad.Listening`, the mapper
subscribed to `KeyboardKeyPressed`) the mod sends `kl=1` and the right stick's up and down send no
mouse wheel: the mapper took the wheel ("mouse scroll") before the stick's key.

**Sticks, triggers and grips are analogue machine keys** (`analogInput`, "Analogue machine keys" in the
VR MOD tab, on by default). The plugin sends how far each is pushed (offset 316, 12 bytes); with the
setting on, `VrPad` holds the input's key from a tenth of the way and hands the loader the amount
(`Loader.SetKeyValue`, 0 there to 1 at 0.95, in 2 % steps). The loader always loads Assembly-CSharp
patched from memory: `MKey.get_Value`'s 1 for a held key becomes `Loader.KeyValue(key)`, 1 unless set.
Every block that reads `Value` then goes as far as the stick is pushed, as a rate: wheels and motors,
steering hinges and blocks, rudders, grid fins, balloons, steering thrusters, and the modding API's
steering and spinning modules. Pistons and the like (pressed or not) stay keys. Off, every value is 1
again and the keys are held at the old points (half the trigger, 0.6 of the stick). An amount counts
only for keys read through this player's machine (`Loader.LocalInput`, the active `Machine`'s private
`inputController`): in multiplayer every player's machine reads its keys through a controller of its own
(`NetKeyInputController`), and on the host the VR player's stick would have scaled the others' wheels.
What travels to the host is held or not, so a machine on another player's server gets whole keys.
While the key mapper listens (`VrPad.Listening`) a stick gives only the direction it is pushed most,
once past half (`MainDirection`): pushed a little off straight, left or right mapped as up or down.
An input the controller is not pushing has the amount 1, not 0: the machine keys menu holds the same
key, and held at nothing a stick direction's key turned no block (`BESIEGEVR_TEST_ANALOG_MENU=1`). `BESIEGEVR_TEST_ANALOG=<0..1>` adds
a wheel on the starting block 3 s into a level (in the machine's own space: in world space it was out of
the build zone, which refuses every run without a word), starts a run, holds the wheel's key at that
value and logs the running copy's `MKey.Value` (the building block's has no input reader and throws).

**A keyboard of the mod's own** (`VrKeyboard`, `HUD/VRKeyboard` in a level, `HUD Cam/VRKeyboard` on the title
and the islands, pane `Title_VRKeyboard` there, placed higher, clear of the store banner; shown and hidden by the
pointing hand's menu button, the other hand's staying Escape: no button on the tools bar needed; hidden
at start, `BESIEGEVR_TEST_KEYBOARD=1` or the test command `keyboard` shows it; not while the simulating
machine has that button as a key). The key under the pointer rises in front of it as other menus' buttons
do (`VrFanUi.FindMenuHover`: each key has a collider and an empty `VrKeyButton`, a type named as a
button; the mouse is muted on the keyboard, so neither takes a click), on its own tile with no dark card
behind it (`VrRig.Backed`: the card was a second background). It stays over important windows, to type
into them (the mod list, options, the multiverse menu): `VrAtlas` packs it with the modal window, and
the plugin counts it with that window for drawing and the controllers (`PaneTarget::overModal`) without
it opening the modal state itself, and draws it after the other menus: drawn before the mod list, the
window covered its top rows. Beside the options window (2059 x 1312) it did not fit, and the packer's one
common cap shrank both to 0.6, the window blurred; over a modal window the keyboard alone is packed at
the largest of 1, 0.75 ... 0.3 of its size that leaves the window whole (`VrAtlas.keyboardScale`). A key grows by 6 px a side in the keyboard's own picture (12 was too much); clear specks 6 px out at
its corners keep its measured rectangle the same, or the plugin moved it as an edge key grew. The
keyboard shares game pixels with what lies under it (an important window's search and tabs, the fanned
bars), so the mouse's pixel does not say which the ray is on: the plugin sets bit 21 of the pose
answer's flags (`kFlagOnKeyboard`, `VrKeyboard.RayOn`) while the pointing ray is on the keyboard or its
raised key, and only then does the keyboard take presses, mute the game's mouse buttons, count as a
window (`IsWindow`) or have its keys' colliders on (they lay over the window and took its mouse
events). While the pointer is on it every camera's `eventMask` is 0 and uGUI's raycasters are off
(`VrKeyboard.Shield`), put back as it leaves: muted clicks did not stop Unity's mouse events, and the mod
list's rows under the keys grew and showed tips. `BESIEGEVR_TEST_ONKEYBOARD=1` holds the bit on, for
tests that click with XTest. Rows of the bars' rounded tiles with labels in Besiege's
font, letters lower case and upper case while CAPS is lit, SHIFT for one key (upper case, the symbols
above the digits and punctuation), BACK repeating while held, ENTER, SPACE; black between the keys is
see-through, as players want it (a dark plate behind the keys was tried and refused). Nothing of another
menu may show in its pictures: it is always drawn apart, and it and its raised key are drawn alone (`VrKeyboard.RenderAlone`: moved for the render onto layer 31, VrPreview's, and drawn by its own
camera with that layer only; drawn by every interface camera the multiverse menu, uGUI, showed round the
risen key). Reported as a window (`IsWindow`: the fanned bars' colliders under its pixels are
sent away). Default place 35° below the line of sight, 0.62 m out, 0.9 scale (`default_panes.h`). Besiege's
text fields (`Selectors.TextHolder`) lose focus on any click outside them (`StayFocusedOnClickOutside` is
false), and a uGUI field on a click on nothing of uGUI's, so the game must never see a click on the keys:
while the pointer is on the keyboard the loader answers no mouse button (`Loader.MouseMuted`:
`Input.GetMouseButton*`, and `GetKey*` for `Mouse0-6`, which is how Besiege reads its left button), unless the
press began off it. The keyboard reads the real button with the mute lifted for its own read and hits its
keys by its own layout in screen pixels (no colliders, no mouse events). Text goes into the game two ways:
`Loader.Type` makes `Input.inputString` answer it the next frame, which every Besiege field reads ("\b"
deletes, "\n" is enter: value boxes, the level editor's snap fields, search fields); and a focused uGUI
`InputField`, or the open chat while `StatMaster.stopHotkeys` says no other field has the keys, gets it
through `ProcessEvent` (or its text, unfocused). ENTER sends the chat as Besiege's own Enter does
(`CanvasInputView.OnEditComplete` needs `GetKeyDown(Return)` that frame, so its controller's `HandleInput`
and `ResetInputField` are called by reflection). `GetMouseButton*` and `get_inputString` are internal calls;
the loader gives each a body as it does `OpenURL` (`GiveBody`). Tested on Monado as LAN host: "Hi" with CAPS
typed and sent in the chat, "2.5" typed into the snap field and committed with ENTER.

**Value boxes drag** (`VrValueDrag`). A trigger press on a Besiege `Selectors.ValueHolder` that travels
12 px becomes a drag: 70 px a mark along a ruler of values for that box (rotation, position or scale
by its path; else its min-max, or round numbers), catching within 0.18 of a mark, the box unfocused
while it lasts and for 3 frames after, so it types nothing. Setting `ValueNumber` raises only
`ValueChangedExternal`; the tools listen to `ValueChanged`, raised by the private `OnValueChanged()`,
which is invoked by reflection: without it the box read 5 and the translate step stayed 0.5. The ruler
is a mesh child of the box named "... Tooltip", so it rises as the box's tip and is no part of its
menu's rectangle; it has no backing, only ticks over a base line as wide at every value, so its
rectangle never changes (with the strip's marks sliding in and out its tile shimmered), and the
values fade out towards its ends. The mouse's x is eased over 60 ms against the hand's tremor. It is the plugin's x for the pointing
hand on its menu, not held inside the window (offset 284 of the pose answer, `Link.DragX`): the mouse
stops at the window's edge, and the level editor's snap fields, 118 px in, could be dragged only two
marks towards it (from 1 to 0.25). The popup holding the box keeps the rectangle it had when the drag
began (`VrFanUi.HoldWhileDragged`): measured afresh it changed with the text by a few pixels, and the
plugin, which centres a popup across its tool, moved the box and its text about under the pointer.
It holds from the press (`VrValueDrag.Pressed`, `PressedFrame`), with the last rectangle measured
before that frame: held only once the drag began, it took the press frame's own measure, and the box
jumped a little between the press and the drag. The ruler's base line runs from its lowest mark to its
highest, to the end ticks' outer edges (ended at their middles, the outer corners were open), no further.
Clear quads at its four corners keep its rectangle the same at every value: the values' glyphs changed
its height, and the plugin, which places a tip by its rectangle, moved the ruler as it was dragged. It
is placed once a drag and kept in its box's frame (Besiege sizes the box's backing to its text: centred
on that every frame, it slid along the tool), and mirrored above a tool with the box's backing, not the
whole box (`MirrorUp`'s tip move; the box's text changed it), by a move kept from the drag's first
frame until it is let go (`rulerMove`): the backing's height too changes a little with the digits, and
the ruler, moved by twice that, jumped up and down a few pixels from mark to mark.
The tools' steps and the level editor's snap fields (`Snap left/.../DivisionFields`) match the same
lines of fields.txt, without 0 (the level editor turns a step at or under
`OptionsMaster.minComponentUnit`, 0.001, into that). Every number box rises
with the same ruler; only its marks and range differ, from three files in `BesiegeVR/Rulers/`
(`VrRulers`): `blocks.txt` (`<block> / <field>: <marks> [| min max]`, the block mapper with a block),
`level-objects.txt` (the same with the level editor's modify tool, the mapper with a level object,
`BlockMapper.Entity`), and `fields.txt` (`<path part>: <marks>`, every other box by its place in the
scene). A field is the mapper's `Selectors.Selector` holding the box, by its `MapperType`'s
`DisplayName` or `Key`: a slider's box is no child of its selector (`Container<MSlider> #1/ValueHolder`),
so the mapper's selectors are searched for the private field that holds it (`SliderSelector.valueHolder`,
found by type, when a drag starts); a box with no selector (the modify window's transform boxes) by
its parent and name, `Rotate/RotYHolder`: a level object's rotation runs -360 to 360 in 45-degree marks
(a `*` line: past a turn the object is back where it was). The box is found under the pointer on every layer an interface
camera draws (the mapper's are on 19, `HUD Cam (Late)`; trying only the tools' 13, 23 and 5 found
none), by every hit along the ray (the mapper's backing is hit first); a `*` object line serves every object, the object's own line wins; a file of
the same name in the config folder is read first. Without a line, a field with a range gets ten even
steps over it, one without round numbers. The first drag of a field logs which file and names it
went by (`value drag: blocks.txt: Wheel / Speed ...`). The block and level-object files were
generated from Besiege's own fields (`BESIEGEVR_DUMP_FIELDS`: a block prefab's mapper types exist only
once placed, so each block is placed far above the machine, read and removed; each level object is
added in the level editor): 117 block fields and 30 kinds of object field. Besiege's sliders are left
alone: only the number box drags. The ruler is drawn over black and sent with flag 8 (key 8 in
`backend_unity_gl.cpp`: alpha is brightness), so its ticks, values and base line, all fading towards
its ends, fade to nothing; as a tip (key 5, opaque wherever not black) they faded to black. A press
on a menu holds the mouse to that menu, on its plane past its edges, until the trigger is let go
(`capture` in `controllers.cpp`): dragged off the menu, the mouse jumped to the world pointer's pixel,
the value to its last mark. The mod's box selection opens only from a press that began in the world
(`boxArmed`): leaving the menu with the trigger held had been a fresh world press. `BESIEGEVR_TEST_DRAG`.

**The Paint tool's skin list rises whole.** Its options (`Paint Tool/BG/Advanced`) hold a
`SkinPaintTool` with 12 skin slots and pages; open or closed is its own `collapsed`, and it is
measured without its tips where the first render of the frame draws it (`paintDrawn`, noted at the
start of `BeforeRender`). Measured as drawn by the drawn-apart renders, it was found closed and only
the selected-skin square rose (128 px): the pages and most skins never showed in the headset. Closed,
that square (the selected skin, under the tool as in the flat game) is what opens the list
(`SkinPaintTool.openButton`), so it rises closed too: raised only while open, the list could never be
opened from the headset. The
block bar's skin picker's tips take the picker's anchor (`AdoptTips`' rule): the plugin shows the
picker 1.6 times its size, and tips raised by their own place stood off their skin.
Closed, the picker is only its tab (the dark strip with the skins icon over the selected block): it is
turned with the block's tile on the arc and stands `TabGap` (4 px) above the tile's rounded top edge
(the tile is drawn larger than the click area the tab stood on); upright it stood askew over the turned
tile. Open, the list stays upright. The block bar's picker is measured at rest: its skins grow under the mouse by
`ScaleOnMouseOverNormalized` (rest `Vector3.one`, 1.4 hovered, 0.85 pressed; not `ScaleOnMouseOver`,
`VrPanes.GrownUnder` reads both), and measured grown the picker widened on that side (the default
skin's left, the right-hand column's right) and the plugin, centring it across its block, moved it
the other way. It keeps `SkinHoverRoom` (24 px) on the sides and below for a grown skin, so the
selected skin's 108 px backing grown is not cut by the tile. Empty slots' silhouettes
(`InactiveSkinIcon`, shader `Silhouette`) are shrunk away for the draw: they draw what is behind them
on the screen, and in the picker's own render that was pieces of its header (a second "< 3" on the
last page, arrow ends, a stray piece under the default skin).
The list is measured without its `BLUR` quad (730 px tall where the list ends at 470: half the
picture was empty; `FitBelowTop` too, which shrank the list to fit that), and is laid out by
`FitBelowTop` as one piece, moved as one transform for the draw: turned upright about the middle of its
bottom edge (turned with its tool it stood at a slant), then moved whole so that edge's middle is on the
middle of the tool's top, then shrunk about it to fit below the screen's top. `MirrorUp` leaves it
alone; its colliders go with the transform and are noted where drawn like any drawn part's. Mirrored
piece by piece (each skin by its own rectangle, each collider apart) and then turned, the skins were
drawn up to 50 px from where they took the click, and could not be picked. It stands
on the dark card (`Raised.Backing`: its empty slots draw block shapes in black, which the popup key
made holes in the list), wholly above the Paint tool: in the game it runs down past the tool's
top, and grown 1.6 times from the tool's edge it covered the tool. Popups
on the bars (`L` 2) are opaque wherever not black (key 5, as tips): see-through, the block bar docked
above the tools showed through the list. Screenshots of it docked on the left controller come from
Monado with `BESIEGEVR_TEST_HANDS` (docs/TESTING.md).
Click areas are kept where drawn by their middles only (`ApplyColliders`), never shrunk with what they
belong to: shrunk to fit, the list's hover area `Custom/BGs/COL` (a bare `UIHoverArea` box over the
whole list, 0.27 units nearer the camera than its buttons) reached over Prev and Next at full size, and
the pages could not be turned. While the list is shrunk, bare hover areas' boxes (no renderer, no other
behaviour: Prev, Next, sort and the search field carry a `UIHoverArea` too) stand 3 units further back
(`PushAreas`, after `ApplyColliders`; a box the fan never placed keeps its own centre, put back when
the list is no longer shrunk or VR stops).
Both skin lists are solid (`Raised.Solid`, flag 16, key 9 in `backend_unity_gl.cpp`): opaque, and a
black pixel is clear only where some direction has no non-black pixel within 64 px, so the margins round
the list go but a black skin inside it stays. Keyed as a popup, the Ballast's and the wooden block's
bottom left skin, a black one, showed as a see-through hole.

**Symmetry's toggles are clicked where drawn, their icons on their tiles.** Placement, Select and Erase
are placed by Besiege late, in screen terms; the fan lays them along their band for the draw
(`RowAlign`), each by its tile (`BG`, `TileRect`): by all it draws, Select, whose arrow's quad is larger
and off its middle, stood off the row. Their colliders stayed where Besiege has them (470 px below,
the panel unmirrored) and no toggle took a click: each part's own `BoxCollider` is set on its tile's
middle as drawn (`TileAt`, noted with the drawn targets). Mirrored above its tool (`MirrorUp`) every
renderer flips by its own rectangle, which put Select's arrow below its tile (Besiege sets the arrow's
quad off to match its picture): a part with a `BG` beside it under an ancestor keeps its offset from
that tile. A toggle that is off has its tile inactive (Besiege's `UIButtonExtended.BG`, `ToggleBG`), so
it is no part to flip: `MirrorUp` flips that tile and its icon together all the same (only a
`UIButtonExtended`'s own `BG`: the skin list's skins have inactive `BG`s beside their icons too, and
it fell apart), and `TileAt` reads the tile's place from its mesh: an inactive renderer's bounds are
empty at the world's origin. Left as they were, an off toggle's icon stood 470 px above the screen
(it showed black) and its click area went to the origin (it could not be switched on again). The row
spans the button across, as in Besiege, its backing `Advanced/BG` moved with it: laid along that
backing, which Besiege places in screen terms, row and backing stood 15 % of a tile beside the turned
button and its column. A tool's drop-down is measured without its tips (`OpenNoTips`): set pivot's tip, two lines
beside the panel, made it 397 px wide instead of 174, and the plugin, centring it across its tool,
moved the panel and its buttons while the tip showed. The tips rise apart (`AdoptTips`).
