# Mod ↔ plugin protocol

Both halves are in the game process:

- **The mod** (`BesiegeVR.dll`) renders both eyes through the game's own cameras and packs
  them, with each menu, into the game window (`VrLayout`, `VrAtlas`).
- **The plugin** (`libbesiegevr.so`, `plugin/`) is the OpenXR side: it predicts the poses,
  takes the finished frame on the render thread, and submits eyes and menus to the runtime.

They talk through four calls (`VrNative.cs`, `plugin.cpp`). The requests keep the paths and
answers of the localhost HTTP endpoint this was while the plugin was a separate program
(Besiege's mod loader refused native code); mod and plugin ship together now, so neither
has to understand an older other half.

| Call | Who | What |
| --- | --- | --- |
| `bvr_request(target)`, `bvr_response(buf)` | main thread, once a frame | sends the layout, returns the pose (below) |
| `bvr_eyes_drawn(poseId, w, h, eyeW, eyeH)` | compositor's `OnPostRender`, after drawing | queues the frame's pose id and the layout it was drawn with; returns a render event id |
| `GL.IssuePluginEvent(bvr_render_event_func(), id)` | the same moment, three times | on the render thread: the drawn window, then each eye, is copied into a hand-off texture (below) |
| `bvr_haptic(hand, amplitude, seconds, hz, delay)` | main thread, any time | queues a vibration (0 left, 1 right; amplitude 0-1 before `hv`; delay in seconds) |

## Pose: `/frame`

```
/frame?v=3&w=W&h=H&l=x,y,w,h&r=x,y,w,h&p=x,y,w,h&m=x,y&n=...
```

The query is the mod's current **layout**, in window pixels, top-left origin:
`w`,`h` window size; `l`,`r` left and right eye; `p` the region holding the menu tiles.

Optional parameters, all about Besiege's menus:

| Key | Value | Meaning |
| --- | --- | --- |
| `m` | `x,y` | The window pixel the mod's picking cameras aim through; the plugin parks the mouse there to point into the world. |
| `n` | `Name,x,y,w,h,v,ax,ay,aw,ah;…` | The menus, in drawing order (last on top). `x,y,w,h`: where the menu is in the game's full-size interface, which covers the whole window underneath and is where the mouse is sent. `v` = 1: by default pin it to the view. `ax,ay,aw,ah`: its tile, packed into the window at up to full size. Names are `[A-Za-z0-9_]`, stable across frames. Optionally followed by `,g,o`: the pane is a button of group `g` (`[A-Za-z0-9_]`) at place `o` in it; the plugin lays a group's buttons out together (docs/DESIGN-BUTTONS.md). Without them, or with `g` empty, the pane is a whole menu. Then optionally `,L,P`: the pane is raised over menu `P`, drawn `L` levels in front of it (1: the button under the mouse, 0.75 cm, its click area reaching up to it; 2: an open popup, 1.5 cm, opaque wherever not black; 3: a tip, 0.75 cm, drawn only, the ray passing through it), at the same offset from `P`'s centre as on screen. Its tile is drawn over black, and black is see-through. `L` 0 with `P` empty: a menu of its own, drawn over black and see-through there (the fanned bars). Then optionally flags: 1 see-through by brightness, softly, rather than only where it is black (the title's logo and corner buttons: text edges fade instead of keeping a dark fringe); 2 shown to the left eye only, 4 to the right eye only; 8 see-through by brightness alone, alpha as bright as the pixel (the value ruler: ticks fade to nothing, not to grey). 16 solid: opaque, a black pixel clear only where some direction has no non-black pixel within 64 px (the skin lists: margins clear, a black skin inside kept). 32 big: a popup shown twice as large again as other popups (the Paint tool's open skin list); tips sent with its anchor grow alike. Then optionally `,ax,ay` (with the flags, 0 if none): a popup's anchor in the same pixels, the middle of the opening tool's edge facing it; the plugin shows popups larger, grown from it and centred across on it. A tip (`L` 3) sent with the same anchor as a popup of the same `P` is that popup's and goes with it, grown alike, wherever it is (a fold-out's tips, beside the panel). `L` 4: the hovered item's 3D model, one eye's half each (`Model_L` with 2, `Model_R` with 4, the same rectangle), 3 cm in front of `P`, drawn only. |
| `f` | metres | How far away what the eyes mostly show is (title planets, table, orbit target). With `eyes-at-focus` the plugin places the eye images at that depth; otherwise 50 m. |
| `b` | `1` | The game is loading a scene (Besiege loads the level editor asynchronously, frames still coming): the plugin shows its spinner and passes the controllers no input, as for a stalled game. |
| `lh` | `1` | Left-handed: the controllers' roles swapped (the left hand points). |
| `kl` | `1` | Besiege's key mapper waits for a key (a key cap hovered): the stick's up and down send no mouse wheel, so they map as machine keys. |
| `z` | `1` | Put every menu back in its default place (the options tab's "Menu window positions"), once. |
| `hv` | `1.00` | Strength of the controllers' vibrations, 0-1 (`vibration`); 0: none, the plugin's own included. |
| `mb` | 1 | Blur the world behind the translucent menus in the eyes (`menuBlur`, the VR MOD tab); absent: no blur. |
| `rh` | metres | How far along the world pointer's ray (play space) the first collider the game would pick lies; the plugin ends that hand's drawn ray there. Absent: nothing hit, full length. |
| `ra` | `left,right` metres | The same for each hand's aim ray sent at offsets 216 and 244 (a ray on no menu), 0 for a hand with nothing hit or no aim; the plugin ends the other hand's drawn ray there too. Absent: neither hit. |
| `o` | 0-1 | How opaque menus' dark backgrounds are (`menuOpacity`, the VR MOD options tab): menus other than the game view are keyed by brightness with at least this alpha. 0: no background, only what Besiege draws bright; 1: opaque. Default 0.72. |

`d`, `t` and `z` are events: each request carries only what happened since the one
before, and the plugin applies each exactly once. A request with no `n` means the mod
found no menus; the plugin then shows the whole panel as one.

Answer `200`, 328 bytes, little-endian:

| Offset | Type | Field |
| --- | --- | --- |
| 0 | u32 | magic `0x31525642` ("BVR1") |
| 4 | u32 | pose id, increments every headset frame |
| 8 | u32 | flags: bit 0 = orientation tracking valid; bits 8-15 = how often the runtime recentred (mod 256): the mod recentres when it changes (no other flag may use bits 8-15); bit 18 = a ray is on a fanned bar (`TopBar`, `BottomBar`) or a part raised from one: the bars keep their clicks though the mouse's pixel lies in a window's rectangle too; bit 19 = the pointing ray is on the block bar's open skin list (`UpBottomBar_skins`) or a part raised with it: with bit 18 and not 19 the mod sends the list's colliders away (it lies over the tools in the game window) and closes it on a click; bit 20 = the bound inputs at 288 are valid (the runtime has bound a profile); bit 21 = the pointing ray is on the VR keyboard (`VRKeyboard`, `Title_VRKeyboard`) or its raised key: the keyboard shares game pixels with what lies under it, and takes the mouse only with this bit |
| 12 | u32 | runtime's recommended eye width |
| 16 | u32 | recommended eye height |
| 20 | f32 | display refresh, Hz |
| 24 | 44 bytes | left eye |
| 68 | 44 bytes | right eye |
| 112 | 28 bytes | aim pose, if flags bit 1: position (3 × f32), orientation (4 × f32) |
| 140 | 28 bytes | left controller's grip pose, if flags bit 2 |
| 168 | 28 bytes | right controller's grip pose, if flags bit 3 |
| 196 | 2 × f32 | left thumbstick (x right, y forward), if flags bit 4: the player walks where the head faces |
| 204 | 2 × f32 | right thumbstick (x right, y up), if flags bit 5 (either axis past the dead zone): where sideways leads the game camera orbits round its target, 90° a second at full tilt; on the title both axes turn the planet and its worlds |
| 212 | f32 | the time knob, if flags bit 6: the left grip holds it (pressed anywhere); degrees the wrist has turned about the controller's pointing axis since, clockwise as the player sees it. The mod moves Besiege's time scale 100 % per 120° from where it was when taken |
| 216 | 28 bytes | left controller's aim pose, if flags bit 16: its ray is on no menu (the mod answers with `ra`) |
| 244 | 28 bytes | right controller's aim pose, if flags bit 17 |
| 272 | u32 | Besiege keys the controllers hold down: bit 0 Space (simulate), 1 Escape, 2 Delete (right grip in the world), 3 F1 (camera reset), 5 Left Shift (no longer pressed; the other hand's trigger held it), 6 Besiege's Rotate key (B, whatever Rotate is bound to); 4 is retired (arrange mode). The mod presses them in the game through the loader's patched `Input.GetKey`, from the frame after it reads them |
| 276 | f32 | the right stick held for a camera reset: seconds so far, 0 when not held or once the reset (`F1`, at 1.5 s) went out. The mod shows its countdown dial from 0.3 s |
| 280 | u32 | raw controller inputs, for machine keys and the world size: left hand bits 0-15, right hand 16-31 (not swapped by left-handed mode); per hand 1 trigger, 2 grip, 4 A/X (the simulate action), 8 B/Y (the rotate action), 16 stick click, 32 menu (the close action), 64/128/256/512 stick up/down/left/right (past 0.6). Read from the existing actions, so a saved SteamVR binding needs no new ones |
| 284 | f32 | the pointing hand's x on the menu it is on or holds (captured), in game pixels, not held inside the window as the mouse is; -1e9 when on no menu. The mod drags value boxes by it |
| 288 | 28 × u8 | what each of the bindings panels' rows is bound to, as the runtime says (`xrEnumerateBoundSourcesForAction`, asked every 2 s), if flags bit 20: `[hand × 14 + row × 2 + k]`, hands left then right, rows trigger, grip, A/X, B/Y, stick, stick click, menu, up to two inputs a row; each the part of the input's path after `/input/`: 0 none, 1 trigger, 2 squeeze, 3 a, 4 b, 5 x, 6 y, 7 thumbstick, 8 trackpad, 9 menu (application_menu, back), 10 system (home), 11 select, 12 other, 13-16 dpad up, down, left, right, 17 view (`kBound*` in common.h, `VrBindingIcons`) |
| 316 | 12 × u8 | how far each analogue input is pushed, 0-255: per hand (left, then right) trigger, grip, stick up, down, left, right; the mod makes them machine keys' values (`VrPad`, "Analogue machine keys") |

Each eye: position `x y z` (3 × f32, metres), orientation `x y z w`
(4 × f32), field of view `left right up down` (4 × f32, radians, OpenXR
signs). OpenXR's `LOCAL` space, right-handed; the mod mirrors Z for Unity.

Flags bit 1 means a controller points into the world, not at a menu. The aim pose is in
the same space, and predicted for the same moment, as the eyes. The mod then aims its
picking cameras down that ray through the pixel it sent as `m`, and the plugin keeps
the mouse on that pixel (see `VrPointer`).

Flags bits 2 and 3: that hand's controller is tracked, and its grip pose (where the hand
holds it, OpenXR's `input/grip/pose`) follows, in the same space and for the same moment
as the eyes. The mod draws a controller there in the eyes (`VrHands`).

The pose is predicted one display period beyond the headset's next frame
(`latency-ms=` in `BESIEGEVR_OPTIONS` overrides), since that is roughly when the game's
image of it reaches the headset.

`503` until the plugin has a first pose, and again once the headset session ends. Three
failures in a row and the mod stops rendering VR and restores the game's own view; it
then asks once a second.

### Controller models (trailer)

When the runtime offers XR_EXT_render_model and XR_EXT_interaction_render_model (SteamVR
does, Monado does not), the answer continues after the 328 bytes:

| Size | Field |
| --- | --- |
| u32 | magic `0x48525642` ("BVRH") |
| per hand (left, then right): | |
| u32 | model version; 0 = no model for this hand. Changes when the model does. |
| u32 | flags: bit 0 = the model's pose below is valid |
| 28 bytes | the model's origin: position, orientation (same space and moment as the eyes) |
| u32 | node count N |
| N × 32 bytes | each moving part (button, stick, trigger): pose relative to its parent node, then u32 visible |

The model itself is fetched once per version, `/model?hand=0|1`, answered with "BVRM"
(u32), the version (u32), N (u32), N node names of 64 bytes each (the order of the
trailer's nodes), the glTF binary's size (u32) and the glTF binary. 404 when the hand has
no model. The mod draws it in place of its own simple controller (`VrHands`, `VrGltf`).

### Model preview (trailer, last)

Always the last 44 bytes of the answer: u32 magic `0x50525642` ("BVRP"), u32 flags (bit 0:
the model's quad is shown), its centre pose (28 bytes, same space and moment as the eyes), its
width and height in metres (2 × f32). The mod renders each eye's half from that eye through
this quad (`VrPreview`).

### `/debug/freeze`

Toggles frozen eyes (`vr freeze` in the console): the plugin keeps submitting the last eyes
with the pose they were rendered at. A runtime that reprojects keeps them fixed in the room
as the head turns; one that does not, on the face.

## Frame: the window and the eyes, handed over on the render thread

The window holds only the menu tiles, packed over all of it. Each eye is a texture of its
own, at the runtime's recommended size times `eyeScale` (the window does not limit it); `l`
and `r` in the query give their size, side by side (`l=0,0,w,h&r=w,0,w,h`).

The compositor draws the menus into the window's back buffer and then calls
`bvr_eyes_drawn(poseId, windowW, windowH, eyeW, eyeH)` with **the pose id the eyes were
rendered with** (not the latest one: they were rendered at the end of the previous frame).
It returns an event id E, a multiple of 4: the mod issues E (the window), makes the left
eye's texture Unity's render target and issues E+1, then the right eye's and E+2. On Unity's
render thread the plugin copies whatever framebuffer is bound for drawing: the back buffer,
flipped, into one of three hand-off textures, and each eye the same size (an antialiased
framebuffer can only be resolved so), all in a GL context it shares with Unity's; after
the right eye it fences them. No texture handles cross over: asking Unity for one waits on
its render thread, and the handle changed while scenes loaded. Its own frame thread takes the newest, waits on the
fence on the GPU, and submits the eyes as quad layers at that pose, so the runtime corrects
for where the head has turned since. The menu tiles are copied on the GPU from the same
texture, with every frame, and from there into one swapchain per menu
(`backend_unity_gl.cpp`); raised parts go through a small shader that makes their black
see-through. Whether a menu shows at all (Besiege keeps some active but invisible) comes
from a 24 × 24 sample of each, read back a frame or two later: a menu not sampled yet, or
all black, is not shown.

The plugin keeps the last 512 poses it handed out and looks the id up; a frame whose id is
unknown (too old) is dropped. A frame that is not new is not copied again; the runtime keeps
reprojecting the last one.
