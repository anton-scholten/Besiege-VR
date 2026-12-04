# Leaving the mod loader

Besiege VR ships from GitHub only from now on, not the Workshop. That lifts every
restriction the two-program design exists for (AGENTS.md, *Why there are two programs*).
This note goes through the code as it is and says, piece by piece, what exists only
because of the loader, what it becomes, and in what order to change it. Nothing here is
built yet; the first section lists what has to be proved before any of it is.

Facts checked for this note (Besiege 1.91, Unity **5.4.0f3**, Linux player):

- The player renders with OpenGL 4.5 on a **separate render thread** (`GfxDevice: creating
  device client; threaded=1` in Player.log). Native GL work has to run there, through
  `GL.IssuePluginEvent`.
- Native plugins go in `Besiege_Data/Plugins/x86_64/`. The game already loads two there
  (`libStandaloneFileBrowser.so`, `sqlite3.so`).
- `Input.get_mousePosition` is a managed wrapper over `INTERNAL_get_mousePosition`.
  The game reads it directly in 31 places, and 66 more go through `InputManager.CursorPosition`.
- Unity's own mouse readers are managed and patchable:
  - `SendMouseEvents.DoSendMouseEvents` (legacy `OnMouse*`, including its `targetTexture`
    skip),
  - `PointerInputModule.GetMousePointerEventData`,
  - `StandaloneInputModule.UpdateModule` / `ActivateModule`.
- uGUI 5.4 has no `BaseInput`, so there is no supported input-override hook. Overriding
  input means patching.

## The shape after

One process. The game is started by Steam as usual, and on Linux it is started through
BepInEx's launch script.

- **BepInEx 5 + Harmony** loads `BesiegeVR.dll` before the game's own code runs. It loads
  on Linux through doorstop's `LD_PRELOAD` (launch option `./run_bepinex.sh %command%`),
  and on Windows through the `winhttp.dll` proxy (no launch option).
  - The plugin is ordinary C# compiled by `dotnet`/`csc` against net35, so modern syntax
    works.
  - There is no blacklist: `System.IO`, `System.Diagnostics` and P/Invoke are all allowed.
- **A native plugin** (`libbesiegevr.so` / `besiegevr.dll`) contains the OpenXR side of
  today's helper: session, swapchains, layers, controllers, render models, and pane
  placement and docking. It gets the game's graphics device from
  `IUnityInterfaces` / `IUnityGraphics`:
  - On Linux, the GLX context current on Unity's render thread.
  - On Windows, the `ID3D11Device`.
- **Textures are handed over, not captured.**
  - The C# side renders each eye and each menu into its own `RenderTexture`.
  - It passes `GetNativeTexturePtr()` and the pose it rendered with to the plugin.
  - On the render thread the plugin copies each texture into its swapchain image:
    `glCopyImageSubData` or `CopySubresourceRegion`. These are GPU-only copies.
- **The headset loop stays independent of the game.** A plugin thread runs
  `xrWaitFrame` / `xrBeginFrame` / `xrEndFrame` at the display rate and resubmits the last
  images when the game has nothing new. This keeps the one property of the helper worth
  keeping: the frame loop never waits on the game.

## Piece by piece

| Today | Why it exists | Becomes | Gain |
| --- | --- | --- | --- |
| Helper as a second process, `launch.*`, `main.cpp`'s game-starting and SteamVR watching | the mod cannot load native code or start a process | native plugin inside the game; the launch option only starts BepInEx (Linux) | one thing to install, start and debug. No helper left behind or started twice, no 503 hand-off at the end of a session |
| `http_server.*`, `VrLink.cs`, `PROTOCOL.md`'s 204-byte answer, model trailer | the only allowed channel is `UnityWebRequest` | P/Invoke calls: `vr_get_pose`, `vr_submit`, `vr_menu_rects` and the like, with plain structs | no wire format to version (`v=`), no poll in flight, no stale-answer handling |
| The stamp (`VrLayout.VrStamp`, `stamp.*`) | the pose used has to travel with the pixels through the window | the pose is an argument of the submit call | the AGENTS.md rule about `renderedPoseId` becomes a function signature |
| Window layout: eyes, stamp row and atlas packed into the game window (`VrLayout`, `VrAtlas`, `VrCompositor`, `VrPanel`) | the window is the only way out of the process | eyes and menus render into their own textures. The window shows the ordinary game, which becomes a spectator view for free | no MaxRects packing. Eye size no longer limited by window size. The game view isn't hidden and redrawn |
| XShm / DXGI capture, PBO ring, capture thread (`capture_x11.*`, about half of each `backend_*`) | same | GPU copy on the render thread | removes the 0.3–5.7 ms upload and the capture thread. Works the same on both platforms |
| Hidden menus found by their pixels (black-area test, Linux only) | the helper sees only pixels | the mod knows which menus it rendered. "Invisible but active" menus (`ZONE COMPLETE`) are ruled out by the state that hides them. If that cannot be found, a 1×1 mip of the menu's own texture is read back | same on Windows. Doesn't depend on the panel being cleared black |
| Mouse and keys injected through XTest / `SendInput` (`input_*`, `controllers.cpp`'s mouse half) | the game's input can only be reached from outside | `Input.mousePosition`, the mouse buttons and the bound keys are answered by the mod (see *Input*) | the real mouse and keyboard stay free. No focus loss, no cursor racing to the window, no fight over the window under Wayland |
| `VrPointer`: eye-camera viewport parked on a free pixel, mouse moved there, `keepMask`, `eventMask` muting on the title | every world pick is `ScreenPointToRay(mouse)` and the mouse is shared with the menus | the menu pointer and the world pointer are two separate inputs. World picks get a patched ray from the controller | removes one of the most fragile pieces. No pixel has to stay free of menus |
| Arrange mode's full-screen shield, `eventMask = 0` | can't stop the game's input without breaking it | input is the mod's to give. In arrange mode the game simply gets none | simpler |
| `VrNoDrag`, enabling and disabling behaviours on a 0.5 s scan | can't change the game's code | Harmony prefix on the drag handlers, skipped while VR runs | no scan, nothing to restore, catches windows the moment they open |
| `VrFanUi`: moving the bars every frame, undoing after drawing (`UndoLifts`), parts moved only between `onPreRender` and `onPostRender`, colliders sent away | Besiege lays the bars out each frame and the mod can only move things afterwards | patch the bars' layout code to place buttons on the arc. Late-placed parts (tips, drop-downs, skin picker) get a postfix on whatever positions them | about 2000 lines become a layout function. Ends the class of bugs this session fixed (tips lifted twice, collider/drawing mismatch, the crash from switching renderers off mid-render) |
| Menus drawn at full window size, then again per menu with the others' renderers switched off (`RenderMenusApart`, `strays`, `QuietPreCull`) | `SendMouseEvents` skips any camera with a `targetTexture`, so the interface cameras had to stay on screen | each menu gets its own camera (a copy of its HUD camera) cropped to that menu, rendering only its layer or subtree into a menu-sized texture. Clicks are sent by the mod's own pointer (see *Input*) | one render per menu at its own size instead of a full-window render plus N full-window renders. No overlap bleeding between menus. No per-frame renderer toggling |
| `VrPace` (vsync and target frame rate) | no access to the runtime's timing | the same idea, fed by the plugin's real display period and its `xrWaitFrame` timing | the pacing decision uses measured headset timing, not a guess |
| `VrSettings`, `settings.txt` in the mod data folder; `panes.txt` and `groups.txt` in `~/.config/besiege-vr` | `System.IO.File` is blacklisted, so two programs kept two stores | one config folder, read and written by the plugin | layout and settings live in one place |
| Besiege's compiler, `tools/build.sh`'s blacklist check, the C# 4 rules (no enums, no `?.`, no `foreach` over `Dictionary.Values`) | the mod is compiled with the game's old `mcs` | `dotnet build` targeting net35 | the C# 4 rules in AGENTS.md and the compiler workarounds go away |
| `VrGltf` parsing models sent over HTTP | models had to come through the link | the plugin hands over vertex and index arrays from `XR_EXT_render_model`, or keeps the glTF parse but reads the bytes directly | less code, no trailer |

What stays as it is: the eye rendering through the game's own cameras (`WaitForEndOfFrame`,
the FOV/aspect fix for the fog effects, local poses restored), follow mode's heading-only
rule, title mode's 3D drawing, walking, the controller drawing, the pane and group logic in
`xr_core.cpp` (placement, docking, `restack`, ghosts, handles), `group.h`, `xr_math.h`, and
the controller bindings.

Roughly 3,000 of today's 13,000 lines exist only to get pixels, poses and clicks across the
process boundary, and about 2,000 more (the fan's move and undo) only because the game's
code could not be changed.

## Latency and smoothness

Today a picture reaches the headset about six display periods after its pose was taken:

1. The pose is polled over HTTP.
2. The eyes are rendered at end of frame.
3. The compositor draws them in the next frame.
4. The frame is presented and captured.
5. The capture is uploaded and submitted.

The eye quads exist because SteamVR here does not reproject that late picture.

In process, the eyes render with the pose `xrLocateViews` predicts for the display time the
plugin's frame thread will submit them at. Their textures are copied on the render thread
the same frame. That is two to three periods, like any native VR game. Two things follow:

- projection layers may be good enough again (`--projection-eyes` becomes worth testing as
  the default);
- depth can be submitted (`XR_KHR_composition_layer_depth`) for runtimes that use it.

The layer cap of 16 stays (it is the runtime's), so menus are still grouped as now.

## Input

The menus are Besiege's own interface, so the controllers still act as a mouse. The
difference is that the mouse is now virtual and lives inside the game.

- **Mouse position and buttons.**
  - A BepInEx **preloader patcher** (Mono.Cecil, before the assemblies load) rewrites every
    `call Input::get_mousePosition` / `GetMouseButton*` in `Assembly-CSharp`,
    `UnityEngine.UI` and `UnityEngine` (`SendMouseEvents`) to call the mod's
    `VrInput` instead.
  - When VR is off, `VrInput` returns the real values.
  - It patches call sites rather than the getter because Mono's JIT can inline a method
    as short as `get_mousePosition`, so a Harmony patch on the getter would be missed by
    some of its callers.
- **Menu clicks.**
  - The controller ray hits a menu's quad (this is already done in the helper code,
    which moves into the plugin). That gives a pixel in that menu's camera.
  - `SendMouseEvents` is patched so that, while a controller points at a menu, it raycasts
    from that menu's own camera and pixel. This also removes the `targetTexture` skip, the
    reason menus render at full window size today.
  - uGUI's `PointerInputModule` gets the same pixel.
- **World picks.** The ray comes from the controller. Two options:
  - Patch the `ScreenPointToRay` call sites (36) through the same preloader rewrite to a
    `VrInput.PointerRay(camera, screenPoint)`, which returns the controller ray while
    world pointing is active.
  - Or keep `VrPointer`'s camera trick, now without moving any real mouse.

  The first is cleaner. The second is already proven, and is the fallback.
- **Keys** (sticks and buttons today become WASD, Ctrl+Z and so on) are answered through
  `InputManager`'s key queries. These are patched the same way, or with Harmony postfixes
  where the methods are large enough not to be inlined.

## Risks, and what to prove first

Each of these is a yes/no question to settle with a throwaway spike before any migration
work:

1. **BepInEx inside Steam's container.** On Linux, Besiege runs inside
   `SteamLinuxRuntime_soldier`. `LD_PRELOAD` from a launch option has to reach the game
   through pressure-vessel. Check that BepInEx 5's doorstop loads a hello-world plugin
   when started from Steam, not only from a shell. Fallback: start
   `Besiege.x86_64` outside the container from our own launch script.
2. **The render thread and the GL context.**
   - Check that `UnityPluginLoad` is called for a plugin in `Plugins/x86_64` on 5.4 Linux.
     Fallback: read `glXGetCurrentContext()` inside an `IssuePluginEvent` callback.
   - Create the OpenXR session with that context (`XR_KHR_opengl_enable`, Xlib binding),
     or with a context shared with it on the plugin's frame thread.
   - MODDING-NOTES records a shared context as a dead end, but that was for CPU *uploads*
     stalling the capture thread. This would be GPU-to-GPU copies, which is a different
     case, though one that still needs measuring.
   - Success: the headset shows a texture rendered by the game, at 90 Hz, while the game
     runs at 45.
3. **SteamVR with an in-process GL client on Linux.** SteamVR's Linux OpenXR runtime
   with OpenGL is less used than Vulkan. If it fails, the plugin can create its own Vulkan
   device and import the game's textures through `GL_EXT_memory_object_fd`. That works, but
   is more code.
4. **Inlining.** Confirm that the preloader rewrite catches every mouse read. A test
   scene logs any frame where `Input.mousePosition` and `VrInput` disagree while VR runs.
5. **Game updates.** Patches name methods. Besiege updates rarely. The plugin checks the
   game version and the presence of each patched method at startup, and leaves VR off
   (normal game) on any mismatch rather than half-working. This matches today's rule that
   a fault switches VR off.
6. **Living beside the game's own mod loader.** Workshop mods still load through the
   game's loader. BepInEx must not interfere with it, and our patches must not break mods
   that touch the same UI (UI Factory). Check with a few popular mods enabled.
7. **Windows.** D3D11 through `IUnityGraphicsD3D11` is the well-trodden path. BepInEx's
   `winhttp.dll` proxy needs no launch option. Lowest risk of the set.

## Order of work

Each step leaves a working game:

1. **Spikes 1–3** above. Stop and rethink if 1 or 2 fails on Linux.
2. **Move the mod to BepInEx, nothing else.**
   - Same code, built with `dotnet`.
   - Settings written with `System.IO`.
   - The helper unchanged.
   - Drop the C# 4 rules and the blacklist check.
3. **Native plugin for the eyes.**
   - `xr_core.cpp`, `controllers.cpp`, `render_models.cpp`, `group.h` and `xr_math.h`
     move into the plugin with a GL/D3D backend that takes texture handles.
   - Eyes and the current menu atlas are submitted from there.
   - Delete capture, the stamp, the HTTP link, `launch.*`, the window layout, and the
     helper.
   - The injected mouse stays for now: the plugin calls the same `Input` interface.
4. **Input in process.**
   - The preloader rewrite and `VrInput`.
   - The controller ray drives the virtual mouse.
   - Delete `input_*` and `VrPointer`'s mouse parking.
5. **Menus apart.**
   - One camera and texture per menu, with clicks through the patched `SendMouseEvents`
     and uGUI module.
   - Delete `VrAtlas`, `RenderMenusApart`, `QuietPreCull`, and the pixel visibility test.
6. **Fan in the game's layout.** Find the methods that place `TopBar` / `BottomBar`
   buttons and their popups, and place them on the arc there. Delete the move and undo,
   `UndoLifts`, and the collider hiding.
7. **Install.**
   - A GitHub release zip: BepInEx 5 (LGPL, redistributable), `BesiegeVR.dll`, the
     preloader patcher, and the native plugins for both platforms.
   - `tools/install.sh` / `install.ps1` unpack it into the game folder.
   - The README gives the one Linux launch option.
   - Uninstall deletes the folders it added.

The docs follow each step. AGENTS.md's *Why there are two programs* and most of
PROTOCOL.md go away at step 3, and the AGENTS.md rules each step deletes go with it.
