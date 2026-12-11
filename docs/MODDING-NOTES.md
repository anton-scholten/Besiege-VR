# Modding notes for Besiege VR

*Until December 2026 the OpenXR side was a separate program, "the helper", which captured
the game window; sections that speak of it, of capture or of the stamp record that time.
It is now the in-game plugin (AGENTS.md).*

What this mod found out about Besiege that is specific to rendering it in VR. The
general findings (drawing to the window, `Camera.Render` on game cameras, the focus
pause, UnityWebRequest polling, the `Dictionary.Values` compiler error) went to the
shared `Besiege-Modding-AI-notes`, note 20 and note 01.

## Cameras in a level

`vr dump` in the sandbox level editor (scene `MasterSceneMultiplayer`), enabled cameras
drawing to the screen:

| Camera | depth | mask | notes |
| --- | --- | --- | --- |
| `Main Camera` | -1 | `0xB777DCB7` | perspective, **DeferredLighting**, near 1.54 far 2600 |
| `Main Camera/3D Hud Cam` | 0.4 | layer 23 | perspective, clear Nothing: gizmos and placement ghosts, belongs in the eyes |
| `HUD Cam/Blur Camera Level Editor` | 0.98 | 0 | perspective, rect = the level editor panel, only a blur effect |
| `HUD Cam` | 1 | layer 13 | orthographic: the mesh HUD (toolbar, block bar) |
| `HUD Cam/WaterRenderFixCam` | -100 | layer 8 | orthographic, 0.01..1 |

Disabled but present: `Planar Reflections`, `Outline Camera` (child of Main Camera),
`THUMB CAM` and `Isometric Screenshotter` (render to textures), several late blur and HUD
cameras for menus.

`MouseOrbit.Instance`: `cam` = Main Camera, `hud3Dcam` = 3D Hud Cam, `farCam` none,
`target` = `CamFollow`, `distance` 47.5 at level start.

So the eye stack is **perspective, drawing to the screen, cullingMask ≠ 0**: Main Camera
and 3D Hud Cam. A mask-0 camera is a screen effect (the editor's blur) and in an eye it
shows as a blurred rectangle hanging in space.

## Eye textures have partial alpha

Main Camera renders deferred and leaves alpha well below 1. Composited with
`Graphics.DrawTexture`'s default material the eyes were see-through, showing whatever the
window held before VR started — a ghost of the full-size toolbar across both eyes. Eyes
are drawn with a `Hidden/BlitCopy` material, which writes colour without blending — and
which samples upside down relative to DrawTexture's default material, so the rect is
passed flipped.

With the game's cameras nested into the panel, nothing draws the rest of the window, so
it kept the full-size HUD from before VR forever. The compositor paints everything but
the panel black first.

## Menus

The level editor's menus, as children of the scene's `HUD` object: `TopBar` (toolbar),
`BottomBar` (block bar), `Snap left` (Level Editor window). `BottomBar` and `TopBar`
include renderers far off screen; `ZONE COMPLETE` is active and "visible" all the time
while showing nothing; so is a uGUI `Canvas/GenericUIPopup`. The general lessons are in
the shared notes, note 20 (*Finding Besiege's menus on screen*) and note 09 (covering the
game rather than disabling the EventSystem).

With the eye cameras' viewport set to `Rect(0,0,0,0)` to hide the game view, Unity still
lists them in `Camera.allCameras`, `Camera.main` still finds the main camera, and
`Render()` into the eye texture still works: hiding the flat view costs nothing in the
eyes and saves the third render of the world.

## Sharp menus and what they cost

The interface cannot simply render into a texture: Unity's `SendMouseEvents` skips any
camera with a `targetTexture` (Besiege's mesh menus answer only legacy mouse events), and
wants the mouse inside the camera's `pixelRect`. So the interface cameras keep the whole
window as viewport — the mouse works at full-size coordinates — and are rendered a second
time into a window-sized texture at end of frame, from which the compositor packs each menu
into the space beside and below the eyes (`VrAtlas`).

Measured on a GTX 1660 Ti, 4K window, level editor, Monado at 60 Hz (game fps is the mod's
own, `vr stats`):

| Change | Game fps | Pose age |
| --- | --- | --- |
| menus in a 1280×720 panel (before) | ~145 | 2 frames |
| menus packed at full size, interface also drawn to the window | 61 | 7.8 |
| same, interface cameras cull nothing for their window render | 90–95 | 2.5–4.3 |
| screen-effect cameras hidden or not; interface texture every frame or never | ±5 | — |

The cull-nothing trick: `Camera.onPreCull` sets an interface camera's `cullingMask` to 0,
`Camera.onPostRender` puts it back. Legacy mouse events read the mask outside rendering,
so clicks still work, and the window render costs a clear. Renders into the interface
texture are skipped by the hook (they have a `targetTexture`).

`Renderer.isVisible` must not be used to find menus once they only render into a texture
every other frame: they are "invisible" on alternate frames and the helper churns.

On the helper's side, the eyes are captured from the window through XShm and uploaded
again. Zero-copy was tried and is not available here: `GLX_EXT_texture_from_pixmap` is
advertised by both XWayland and NVIDIA's client GLX, but `glXCreatePixmap` on the game
window's composite pixmap fails with `GLXBadPixmap` ("extension NV-GLX missing") — NVIDIA's
path exists only on its own X server. Uploading from a second, shared GL context on the
capture thread was also tried and was slower (27–35 headset fps against 44): waiting for
each upload to finish stalls capture on a GPU the game already saturates. A zero-copy
Linux capture would need DRI3 dma-buf export imported into Vulkan or EGL.

What does work is sharing memory instead of a context: three PBOs made with
`glBufferStorage(... GL_MAP_PERSISTENT_BIT | GL_MAP_COHERENT_BIT)` and mapped once. The
capture thread copies the eyes from XShm into a free one (the copy it made anyway), the
frame loop issues `glTexSubImage2D` from it and a `glFenceSync`, and frees the buffer when
the fence has passed. On a TITAN Xp with the G2 at 90 Hz, 4K window, eyes 1608x1608: upload
5.7 ms, 60 headset fps, 48 game fps before; 0.3 ms, 90 and 81 after.

Eyes are therefore capped at the runtime's recommended size (`supersample`, default 1): no
point capturing 1493×1608 for a display that asks for 896×1007.

## The window

- Unity sets **no WM_CLASS** on Besiege's X11 window (`resourceClass` empty in KWin); its
  title is exactly `Besiege`. The helper matches the class *or* an exact title.
- Fullscreen 3840×2160: eyes 1432×1432 each, stamp row at y=1432, panel 1280×720 below.
- The helper's XShm capture includes overlays drawn into the game's swapchain (MangoHud).

## Numbers

GTX 1660 Ti, 4K window, level editor, helper `--no-xr` at 85 poses/s: 68 stamped game
frames a second reached the helper, pose age 2 frames (about 22 ms). On the title screen
(all orthographic, bloom and edge detection on the main camera) it was 42 and 6.6.

## SteamVR on Linux

The headset itself: [HP-Reverb-G2-V2-on-Linux](https://github.com/anton-scholten/HP-Reverb-G2-V2-on-Linux). What matters to the mod:

- SteamVR on NVIDIA runs without async reprojection, so the game's frame rate shows in the
  headset: `VrPace` holds it to the display rate or half of it.
- Started by Steam, `%command%` for Besiege is `steam-launch-wrapper -- reaper ... --
  SteamLinuxRuntime_soldier/_v2-entry-point ... -- Besiege.x86_64`: the game runs in the
  soldier container, the helper prefixed to it outside, on the host. X11 capture, XTest and
  localhost HTTP all cross that boundary.

## Driving the game for tests

With nobody at the keyboard, XTest through ctypes (`libXtst.so.6`, no packages) reaches
Besiege under XWayland, including its collider-based menus. The title screen's menu
items drift, so a click has to be placed from a capture taken just before it. A KWin
script over DBus (`qdbus6 org.kde.KWin /Scripting loadScript`) can raise the window.

## Toolbar buttons as panes

`VrSettings.ButtonMenus` (default `TopBar,BottomBar`; `vr buttons on|off`) names HUD children
that `VrPanes.Detect` reports as one pane per button, not one per menu. Written from the code,
not yet seen running in the game.

A button is a transform under the menu that is active, has an enabled `Collider` and a
`MonoBehaviour` whose type, or any base type, has "Button" in its name (`UIButton`,
`UIButtonExtended`, `BlockButtonControl`, `BlockTabButton`, ...) or is `ClickBehaviour`.
Type names come from `Type.ToString()`: `Type.Name` is `MemberInfo::get_Name`, which the loader's
blacklist refuses (as does referencing the `InternalModding` types).

**Every** such transform counts, nested ones too, measured by its collider, not by what it
draws: the block bar's block buttons sit inside their category tab (stopping at the outermost
button hid them all), and a tooltip under a button grew its drawn area on hover.

Names are `Menu_path_to_button`, at most 36 characters; longer ones keep their first 29 and end
in a hash of the whole path, so deep buttons stay distinct. Siblings of the same name are told
apart by `Add` in hierarchy order. Order within a group is left to right (8 px buckets), then
top to bottom.

All buttons of a menu share one render (`RenderMenusApart` renders once per menu, hiding the
other menus' renderers, then copies each button's rectangle); one render per button would
be dozens of full-window renders a frame. `VrAtlas` tiles under 128 px grow in 16 px steps
instead of 64.

## The level editor crashed with the plugin in the game: GLIBC_TUNABLES

With OpenXR in-process (step 3), SteamVR's title screen worked and opening the level editor
crashed: Unity 5.4's allocator only tracks five 4 GB address windows (Besiege-Modding-AI-notes,
`01-loader-and-blacklist.md`). `run_besiegevr.sh` sets
`GLIBC_TUNABLES=glibc.malloc.mmap_max=0:glibc.malloc.arena_max=1`, so everything glibc hands out
comes from the brk heap. Started without that script (plain `%command%`), the crash comes back.

## SteamVR crashed twice: the game started it, with our environment

December 2026, G2 on SteamVR 2.19.6. The game came up while SteamVR (started by hand) was
running; its server vanished without a log line a second after the plugin's first instance
connected (`xrCreateInstance` failed, -2), and SteamVR's client inside the game started a new
`vrserver`, `vrmonitor`, `vrcompositor` and `vrwebhelper` as the game's children (their output is
in `vr.log`). They inherited `run_besiegevr.sh`'s `LD_PRELOAD=libdoorstop.so`, `DOORSTOP_*` and
`GLIBC_TUNABLES`. When that session ended (state 8), another server came up, found no headset
(Oasis: `Failed to open MRUSBHost.dll`, the old one still held it) and quit at once; the plugin
saw a `vrserver` and created an instance against it, and the client started yet another, which
crashed as it quit (`/tmp/dumps/crash_*_2.dmp`, the game's variables in its environment). The
first silent death is SteamVR's; the crashing servers were ours to start.

The plugin now takes the launch script's variables out of the game's environment in
`bvr_start` (`scrubLaunchEnvironment`), and trusts a `vrserver` only once the same pid has run
5 s, and never the one its last session ran against.

## Menus late and jumping on hover: the readback, not the game

Measured in the level editor on SteamVR (TITAN Xp, 4K window), the first plugin build still
handled menus the way the window capture had: read the menu area back to a mapped buffer,
cut tiles on a worker thread, upload them again, and wait until the packing had been the
same for 50 ms. The cut alone took 55 ms; with tips and hovered buttons changing the packing
every few frames, menus showed 100 ms or more late, or not at all while the pointer moved.
The frame now carries its own layout, so no wait is needed, and the tiles are copied on the
GPU with every frame (0.15 ms). Only a 24 × 24 sample per menu comes back to the CPU, for the
all-black test.

The same session: headset 90 fps with a few missed frames, game 40 fps against the 45 it is
held to, render-thread hand-off 0.1 ms. What holds the game below 45 is the game's own
frame: eyes, the interface drawn at 4K, and the window composite (`vr stats`).

## Opening the level editor takes 9.5 s, and it is the game's

`Player.log` has `scene <name> loaded: that frame took N s` for every scene change
(`VrRig.TimeSceneLoads`; `Application.LoadLevel` blocks one frame whole). Started flat through
`run_besiegevr.sh` with `BESIEGEVR_RUNTIME` naming no runtime and `BESIEGEVR_LOAD_LEVEL=
MasterSceneMultiplayer` (the level editor's scene), December 2026, TITAN Xp: 9.52 s with the
script's `GLIBC_TUNABLES`, 9.65 s without. The tunables cost nothing measurable and the mod is
idle while the scene loads, so there is nothing of ours to shorten. Besiege reads its skins
(162 MB here) on that load.

## The runtime's controller model disappeared in a level

The G2 model from SteamVR (`VrGltf`) was built once per model version into a GameObject
of its own, and the title screen showed it. Entering a level destroyed that GameObject with
the scene; the version had not changed, so nothing fetched it again, and the stand-in
showed. It is `DontDestroyOnLoad` now, and a model found destroyed is fetched again.

The fix did not show the model either (December 2026): fetched and built, never seen. `Player.log`
now says once per scene and hand where it went (`left controller model in <scene>: at ..., grip
at ..., apart ...`): model against grip, renderers, bounds, shader, and the main camera's mask.

## The title's haze: `Quad Big`

The title logo and corner menus showed on a hazy background in VR although none has a backing
plate (`BESIEGEVR_DUMP_TREE`): `HUD Cam` has a child `Quad Big` (`MenuPlanetGlow`, additive,
about 5000 × 6000 pixels, layer 19), drawn by `Title CAm` together with the logo. Each title
menu drawn apart had it behind it. Hiding the other children of each menu's parent, as already
done for `HUD`, removes it.

The report from the headset (December 2026): "0/7 renderers shown" in both scenes. Every mesh
of SteamVR's G2 model hangs from one of its seven moving parts, and the runtime's per-part
`isVisible` had switched all of them off; on the title the model also lost its located pose
for frames at a time, and the stand-in was drawn in those. The mod now ignores visibility that
would hide every part, and keeps the model on the grip between located frames.

## Loading: the game's frame is the signal

Besiege loads a scene inside one frame. The plugin's own loop goes on, so it sees the game
stop handing frames: after 0.3 s it shows a spinner and holds the controllers, which needs no
hook into the game's loading at all and so cannot break it.

## The credits ran by in a second

Clicking "BY SPIDERLING" loads the `CREDITS` scene, and in VR it was back on the title almost at
once. `CreditsNewController.RollCredits` moves its text with `Translate(0, speed, 0, Space.Self)`
until the last line passes the top of its canvas; `Translate` moves in world units, which on an
overlay canvas are pixels and on the camera canvas the mod turns it into about a hundredth of one.
The fix scales `scrollSpeed` while the canvas is converted. The scene's canvas has three children
(header, the masked names, footer); they are one window now, at 3640 × 2160 above the 90 %
whole-screen rule, so the name `Credits` is exempt from it.

## The settings fold-out's tips (December 2026)

Reported: the tips of the settings fold-out (opened from the tools' cog) sat offset. Measured on
Monado with the fold-out open and the pointer on its tooltip switch: the tip's renderers in the
window and the raised tip in the headset agree to about 30 pixels, and Besiege itself places a
right-column switch's tip over the left column (its `Tooltip` at local x -1.06 beside a column
0.76 wide). Tips ease in from the right for a few frames; the first rectangle the mod logs is
from that. Nothing in the mod moved them; if it is seen again, note which switch and where the
tip stood.

## Monado and the opaque window probe

The title's options window was invisible in VR: the plugin hides a menu whose 24 × 24 nearest
sample is all but black, and that window is a few lines of text on a large empty card. Fixed
windows skip the probe. A see-through veil for modal windows, a quad layer 2.4 or 8 m wide half a metre
from the head (VIEW or LOCAL space), was not drawn by Monado at all; 0.3 m wide was. The
darkening is drawn into the eyes by the mod instead.

## Menu round of December 2026: what was measured

- **Expansion worlds in front of a window.** With `titleDistance` 0.9 m the expansions' worlds,
  brought 0.4 m nearer, came to 0.49 m from the eye: a window in front of them would have been at
  0.32 m. `titleSandboxesCloser` is 0.3 (worlds at about 0.52 m) and fixed windows on the title
  stay at least 0.35 m away. The title's focus depth follows the nearest world in view
  (`VrTitleFx.NearestWorldMetres`, logged as "title: nearest world").
- **Mod list glide.** The test machine's mod list scrolls barely two rows, so the drag glide
  (`VrDragScroll`, deceleration 0.135 a second like `ScrollRect`) could not be seen there; it
  ends at the list's ends.
- **Icon brightness.** In the level editor's window and the fanned bars the backgrounds measured
  (3,3,8) to (6,6,8); the objects' and blocks' pixels mostly above 20/255. The icon ramp (key 1
  and 6) is opaque from 0.08.
- **Testing links without a browser.** `PATH=<dir with a fake xdg-open>:$PATH` before the launch
  script: Unity's `OpenURL` ran the fake (it logged the Discord invite), the loader logged
  "link opened", the notice showed.
- **Test hooks used.** `BESIEGEVR_CLICK_UI="Buttons/Destroy"` opens the destroy question in the
  level editor; `BESIEGEVR_CLICK_ISLAND=LevelSelect` (or 2-4) opens a world's islands;
  `BESIEGEVR_DUMP_TREE` now prints each RectTransform's rect and anchors and each Graphic's alpha.

## Second round of December 2026: what was measured

- **Test launches need Steam's app id.** Started by hand through `run_besiegevr.sh` without
  `SteamAppId=346010 SteamGameId=346010`, Besiege logged "Steam is not initialized" and the level
  editor never came up (a NullReferenceException in `BesiegeEntryPoint.InvokeEntryPointHandler`).
  Not the plugin's environment scrub: the same with `BESIEGEVR_KEEP_ENV`.
- **Quads from behind.** Monado did not draw a quad layer seen from its back at all; the menu back
  is a quad turned round, tested with `BESIEGEVR_TEST_BACKS` (the back image, unturned) because
  the simulated head does not move.
- **Island picking.** Aimed at a level's collider (`BESIEGEVR_AIM_AT`), the ray and Unity's mouse
  events agreed (`Trial Rise`); the levels' Title_*_TT names are not their object names (Trial
  Rise showed "Marksman's Pass"). Aimed at a figure on an island with no collider of its own, the
  new hit box took the event (`300 Men`).
- **The file browser is the whole screen wide** (3351 × 499 px on opening, its pages filled in
  after). On the monitor during VR it looks small and top-left: that is the packed window, not
  Besiege's layout. Twice its size ran out of the view; important windows are capped at 1.4 times
  their distance across.
- **The achievements from a level's Home menu** are `Canvas_Achievement_UI_List`; the Home menu's
  book (`OpenAchievementsList`, `DisableObjOnClick`) closes the Home menu as it opens them.
- **Level settings** are `LEVEL_SETTINGS`, a HUD child measured with a 48 px margin; their rule
  rows are not raised on hover (the last rule rose with a highlight of the wrong size).
- **Hooks used.** `BESIEGEVR_CLICK_UI="Open Button"` opens the file browser in the level editor,
  `"+HUD/CLEAR LEVEL WARNING"` the delete question, `"+HUD/RETURN TO MENU;BOOK"` the achievements
  from the Home menu, `"+HUD/LEVEL SETTINGS"` the level settings. `BESIEGEVR_AIM_AT` logs the
  pointer pixel; the Monado window has to be moved off that pixel before parking the mouse on it.

## Third round of December 2026

- **The logo leaned.** Title_TITLE_BIT's saved orientation had a 7 degree yaw: it faced the head as
  it was when first placed. Fixed windows and `Title_*` panes in space now face the LOCAL origin
  (the recentre point) every frame.
- **The right stick did nothing in a level in table mode.** `ComputeAnchor` keeps its own heading
  there (`tableYaw`), so turning `MouseOrbit.x` showed nothing; the stick turns `tableYaw`. (Table mode was removed in December 2026.)
- **The expansions take the mouse on a sphere at their origin**, `Mover/MAIN/DLCS/SPACE DLC` and
  `WATER DLC`; the water world is drawn metres off it. Each gets a trigger box round its meshes.
  They come `titleExpansionsCloser` metres nearer (`Nudge` on `Mover/MAIN/DLCS`).
- **The black hole** ("black hole 3", not found by `GameObject.Find`: found by its `LookAtCamera`)
  is three quads at -0.17, -0.38 and -0.63 m that LookAtCamera turns to its own camera; from the
  headset's side they were three planes. For the eyes' render it faces the head (+Z at it), put
  back after. Its SphereCollider is much smaller than the swirl: a trigger box round the quads.
- **Islands' boxes** take the island collider, everything drawn on it, and the top quarter of the
  pillar (down to a quarter of the way from the island's bottom to the lowest mesh). Boxes of
  neighbouring levels overlap where their bounds do; the nearer one wins.
- **Lit handles read orange**: (0.80, 0.18, 0.13) at 0.95, written as bytes (sRGB off). Now
  Besiege's red (0.86, 0.16, 0.27), opaque.
- **LevelTitle** (a level's name and description as it opens) is a fixed window at the horizon,
  straight ahead of the play space; not modal, and still hidden by the black-sample probe when it
  fades.
- **Render resolution** in the VR MOD tab is `eyeScale` as a percentage (30-100); eye textures are
  remade at the new size the next frame. The fan toggle is gone; `fanUi` in settings.txt is ignored.

## Fourth round of December 2026

- **Tolbrynd's far middle levels took no clicks.** Not a wall in the scene (`BESIEGEVR_DUMP_TREE=colliders`
  listed none): our own level boxes. One axis-aligned box round everything on an island was mostly
  air: Odd Contraption's reached 10 units sideways over Surrounded, and the near levels' boxes rose
  5 units above their islands, in front of the far ones. Now one box per mesh on its own transform,
  plus the island and pillar top: 247 boxes for Tolbrynd's 19 levels. Aimed at Surrounded, Unity's
  mouse events reached it.
- **The black hole's box** round all its quads was 2.6 × 3 × 2 m and reached over the MULTIVERSE
  statue; now a cube the size of the sandboxes' statue's collider (0.8 m), on the hole.
- **The expansions** are placed by the statue's drawn middle mirrored across the planet's middle
  along the title camera's right; each frame from their home position, so nothing creeps.
- **A lower game resolution**: the test machine's prefs held 2560 × 1440 fullscreen on a 3840 × 2160
  screen. Unity rendered the game into a 2560 × 1440 framebuffer (the plugin's capture was right),
  the window stayed 3840 × 2160, and Input.mousePosition was the X pointer times 2/3. The plugin
  put the X pointer at game pixels: every click landed at 2/3 of its place. Scaled now; with
  `test-pointer` the mouse read back exactly the pointer pixel.
- **No card behind the island texts.** The kingdom name's `TITLE` has a BoxCollider, so it rose as
  a hovered button and stood on the dark rounded card raised buttons get. Besiege draws nothing
  behind it (the window's island picture is black there).
- **LevelTitle measured 516 × 1112 from the screen's top** for a 170-pixel title: `r_title_3`, an
  empty DynamicText, has zero-size bounds at y = -2160, clipped to 0. Zero-size renderers are not
  counted any more; nor are LevelTitle's dust particles.
- **Render resolution** default 100 %; the user's settings.txt had 0.7 from testing and was set to 1.
- **Stutter**: written up in [STUTTER.md](STUTTER.md), not yet measured on the G2.
