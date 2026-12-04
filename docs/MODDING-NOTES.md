# Modding notes for Besiege VR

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
