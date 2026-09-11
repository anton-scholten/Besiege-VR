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

## The window

- Unity sets **no WM_CLASS** on Besiege's X11 window (`resourceClass` empty in KWin); its
  title is exactly `Besiege`. The helper matches the class *or* an exact title.
- Fullscreen 3840×2160: eyes 1432×1432 each, stamp row at y=1432, panel 1280×720 below.
- The helper's XShm capture includes overlays drawn into the game's swapchain (MangoHud).

## Numbers

GTX 1660 Ti, 4K window, level editor, helper `--no-xr` at 85 poses/s: 68 stamped game
frames a second reached the helper, pose age 2 frames (about 22 ms). On the title screen
(all orthographic, bloom and edge detection on the main camera) it was 42 and 6.6.

## Driving the game for tests

With nobody at the keyboard, XTest through ctypes (`libXtst.so.6`, no packages) reaches
Besiege under XWayland, including its collider-based menus. The title screen's menu
items drift, so a click has to be placed from a capture taken just before it. A KWin
script over DBus (`qdbus6 org.kde.KWin /Scripting loadScript`) can raise the window.
