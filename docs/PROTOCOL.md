# Mod ↔ helper protocol

Two halves, because Besiege's mod loader refuses native code (P/Invoke,
`System.Diagnostics`, `System.IO.File` are all blacklisted) and the Linux
Unity 5.4 player has no OpenVR device:

- **The mod** renders both eyes through the game's own cameras, into the game
  window, and asks the helper for the head pose.
- **The helper** is an ordinary OpenXR app. It serves the pose, captures the
  window, and submits what it captured to the runtime.

## Pose channel: HTTP on localhost

`UnityWebRequest` is the one network API the blacklist leaves alone. The mod
keeps exactly one request in flight and starts the next as soon as one
finishes, so it polls at the game's frame rate.

```
GET http://127.0.0.1:47811/frame?v=1&w=W&h=H&l=x,y,w,h&r=x,y,w,h&p=x,y,w,h&s=x,y,cell,bits
```

The query is the mod's current **layout**, in window pixels, top-left origin:
`w`,`h` window size; `l`,`r` left and right eye; `p` the region holding the menu tiles
(what the helper captures besides the eyes); `s` stamp origin, cell size and bit count
(always 64).

Optional parameters, all about Besiege's menus:

| Key | Value | Meaning |
| --- | --- | --- |
| `m` | `x,y` | The window pixel the mod's picking cameras aim through; the helper parks the mouse there to point into the world. |
| `n` | `Name,x,y,w,h,v,ax,ay,aw,ah;…` | The menus, in drawing order (last on top). `x,y,w,h`: where the menu is in the game's full-size interface, which covers the whole window underneath and is where the mouse is sent. `v` = 1: by default pin it to the view. `ax,ay,aw,ah`: its tile, packed into the window beside and below the eyes at up to full size — what to capture. Names are `[A-Za-z0-9_]`, stable across frames. (Protocol v1 sent only the first five; the tile was the same rectangle.) Optionally followed by `,g,o`: the pane is a button of group `g` (`[A-Za-z0-9_]`) at place `o` in it; the helper lays a group's buttons out together (docs/DESIGN-BUTTONS.md). Without them, or with `g` empty, the pane is a whole menu. Then optionally `,L,P`: the pane is raised over menu `P`, drawn `L` levels in front of it (1: the button under the mouse, 0.75 cm, its click area reaching up to it; 2: an open popup, 1.5 cm; 3: a tip, 0.75 cm, drawn only, the ray passing through it), at the same offset from `P`'s centre as on screen. Its tile is drawn over black, and black is see-through. |
| `f` | metres | Optional. How far away what the eyes mostly show is (title planets, table, orbit target). The helper places the eye images at that depth so they stay put as the head moves; without it, 50 m. |
| `a` | `1` | Arrange mode: the player is moving menus, the game is ignoring clicks. |
| `d` | `Name,dx,dy` | Arrange mode: the mouse dragged that menu this many window pixels since the last request. |
| `t` | `Name` | Arrange mode: flip that menu between pinned in space and pinned to the view. |
| `z` | `1` | Arrange mode: put every menu back in its default place. |

`d`, `t` and `z` are events: each request carries only what happened since the one
before, and the helper applies each exactly once. A request with no `n` means the mod
found no menus; the helper then shows the whole panel as one.

## Menus

The helper gives each menu its own swapchain and quad layer, cropped from the panel
capture. A view-pinned menu is submitted in `VIEW` space at a yaw, pitch and distance
from the head; a space-pinned one in `LOCAL`. Space-pinned menus are drawn first, then
view-pinned ones, then the cursor. Places are kept per menu name in
`~/.config/besiege-vr/panes.txt` (`%APPDATA%\besiege-vr\panes.txt` on Windows). Each line: name, anchor
(0 space, 1 view, `2 + hand + 2 × stack` docked to a controller, hand 0 left 1 right, stack 0
nearest the hand), then the place and scale.

Response `200`, `application/octet-stream`, 196 bytes, little-endian:

| Offset | Type | Field |
| --- | --- | --- |
| 0 | u32 | magic `0x31525642` ("BVR1") |
| 4 | u32 | pose id, increments every headset frame |
| 8 | u32 | flags: bit 0 = orientation tracking valid; bits 8-15 = how often the runtime recentred (mod 256): the mod recentres when it changes |
| 12 | u32 | runtime's recommended eye width |
| 16 | u32 | recommended eye height |
| 20 | f32 | display refresh, Hz |
| 24 | 44 bytes | left eye |
| 68 | 44 bytes | right eye |

| 112 | 28 bytes | aim pose, if flags bit 1: position (3 × f32), orientation (4 × f32) |
| 140 | 28 bytes | left controller's grip pose, if flags bit 2 |
| 168 | 28 bytes | right controller's grip pose, if flags bit 3 |
| 196 | 2 × f32 | left thumbstick (x right, y forward), if flags bit 4: the player walks where the head faces. Helpers from December 2026 send 204 bytes; the trailer follows at 204 (at 196 from older helpers) |

### Controller models (trailer)

When the runtime offers XR_EXT_render_model and XR_EXT_interaction_render_model (SteamVR
does, Monado does not), the answer continues after the 196 bytes:

| Size | Field |
| --- | --- |
| u32 | magic `0x48525642` ("BVRH") |
| per hand (left, then right): | |
| u32 | model version; 0 = no model for this hand. Changes when the model does. |
| u32 | flags: bit 0 = the model's pose below is valid |
| 28 bytes | the model's origin: position, orientation (same space and moment as the eyes) |
| u32 | node count N |
| N × 32 bytes | each moving part (button, stick, trigger): pose relative to its parent node, then u32 visible |

The model itself is fetched once per version:

```
GET http://127.0.0.1:47811/model?hand=0|1
```

answered with "BVRM" (u32), the version (u32), N (u32), N node names of 64 bytes each (the
order of the trailer's nodes), the glTF binary's size (u32) and the glTF binary. 404 when
the hand has no model. The mod draws it in place of its own simple controller (`VrHands`,
`VrGltf`).

Flags bits 2 and 3: that hand's controller is tracked, and its grip pose (where the hand
holds it, OpenXR's `input/grip/pose`) follows, in the same space and for the same moment
as the eyes. The mod draws a controller there in the eyes (`VrHands`). Older helpers
answer 112 or 140 bytes and older mods read only the first 140, so the two still work
together in either direction.

Flags bit 1 means a controller points into the world, not at a menu. The aim pose is in
the same space, and predicted for the same moment, as the eyes. The mod then aims its
picking cameras down that ray through the pixel it sent as `m`, and the helper keeps
the mouse on that pixel (see `VrPointer`). A 112-byte answer is an older helper with no
pointer.

Each eye: position `x y z` (3 × f32, metres), orientation `x y z w`
(4 × f32), field of view `left right up down` (4 × f32, radians, OpenXR
signs). OpenXR's `LOCAL` space, right-handed; the mod mirrors Z for Unity.

The pose is predicted one display period beyond the headset's next frame
(`--latency-ms` overrides), since that is roughly when the game's image of it
reaches the headset.

`503` until the helper has a first pose. Anything else, or no answer within a
second, counts as a failure; three in a row and the mod stops rendering VR and
restores the game's own view.

## Frame channel: the window itself

```
+-----------+-----------+
| left eye  | right eye |
+-----------+-----------+
| stamp               (64 cells × 8 px, one row)
+---------------+
| UI panel      |   game view + interface, nested into this viewport
+---------------+
```

The helper reads the window over X11 (XShm), which XWayland also answers.
Eyes are sized from the field of view's aspect and whatever fits beside the
panel; `eyeScale` and `panelFraction` in the mod's settings trade between them.

## The stamp: which pose a frame was rendered with

64 black/white cells, least significant bit leftmost:

| Bits | Value |
| --- | --- |
| 0–7 | `0xB2` start mark |
| 8–39 | pose id |
| 40–55 | check: `(id ^ (id >> 16) ^ 0x5A5A) & 0xFFFF` |
| 56–63 | `0x4D` end mark |

The helper keeps the last 512 poses it served. It reads the stamp from the
**same** capture as the eyes, looks the id up, and submits the projection
layer with *that* pose and field of view. The runtime then reprojects from
the pose the image was rendered at to where the head is now, so the delay
through game, capture and upload costs positional accuracy but not the
rotational latency that makes people sick.

A frame whose stamp has not changed since the last upload is not captured or
uploaded again; the runtime keeps reprojecting the last one.
