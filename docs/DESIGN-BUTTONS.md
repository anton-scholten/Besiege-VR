# Design: toolbar buttons around the player

Status: built (steps 1-4, block bar in step 5). Changed after the first headset try: arcs
are **fans** — buttons upright along half-circles, left to right like a rainbow, on a flat
blended layer (`layoutFan`) — not cylinder layers, which wrapped round like a bracelet. Buttons
are measured by their collider, nested buttons included (blocks sit inside their category tab;
tooltips no longer resize a button). Placement of groups is saved in `groups.txt` beside `panes.txt`.

## Goal

Besiege's toolbars (top bar, block bar, level editor window) as buttons arranged for VR — in an
arc around a controller or around the player — instead of flat strips cut from the screen.
Every group can be moved and resized with handles. Clicking stays Besiege's own: nothing of the
game's interface is reimplemented.

## How it fits what exists

The mod finds things on the screen, the plugin decides where they are in the room. That stays.

- **Mod:** for chosen menus (`TopBar`, `BottomBar`, `Snap left`), report each **button** as its
  own rectangle instead of one rectangle for the menu. A button is a transform under the menu
  with a collider and a Besiege button component (`UIButton` and its kin, `BlockButtonControl`,
  `BlockTabButton`, `BlockSubTabButton`). Name: its path (`TopBar/Mover/Translate Tool`), stable
  across frames. Each carries its **group** (the menu it came from) and its order in the group.
  Buttons are drawn apart (as menus are now) so their tiles are clean.
- **Plugin:** composes each group's buttons into **one texture** in its chosen arrangement and
  shows the group as **one layer**: a flat quad, the fan's arcs drawn into it (cylinder layers were tried and
  removed). One layer per group, not per button, because the runtime limits
  layers per frame (to be read from `XrSystemGraphicsProperties::maxLayerCount` first).
- **Input:** the controller ray hits a group's quad → which button, and where on it →
  that button's pixel in the window → the plugin moves the game's mouse there. The same path
  menus use today, so hover, tooltips, toggles and drag work unchanged.

## Arrangements

Per group, saved in `panes.txt` like menu places:

| Arrangement | Use |
| --- | --- |
| Arc around a controller (palm-up, about 15 cm out) | tools: move, rotate, mirror, erase, paint |
| Arc around the player, at waist height | the block bar: categories, then that category's blocks |
| Flat panel (today's) | windows with text and lists: level editor, mapper, options |

Defaults: top bar tools on the left controller, block bar as a waist arc in front, windows
as panels in the room.

## Handles

Arrange mode, and with it the groups' grab bars, has been removed; groups (shown only with
`vr fan off`) stay where they are first placed. As it was: every group showed a grab bar on its top
edge and a dot on each end:

- trigger on the bar: move the group (in the room, or onto a controller as docking works now);
- trigger on an end dot: drag to resize (button size and spacing scale together);
- thumbstick while holding the bar: arc radius (in/out) and curvature.

## Hard parts

- **Changing contents.** The block bar's buttons are created per category (`BlockButtonCreator`)
  and change when a tab is picked; the object list scrolls. Groups lay out whatever buttons they
  have each time; the arc's angular size grows with the count up to a limit, then wraps a row.
- **Popups that belong to a button** (Global/Pivot/Linked under the move and rotate tools, block
  sub-tabs): shown next to their button, in the same group texture, while open.
- **Tooltips:** come out of the button's own hierarchy; shown under the button in the group.
- **Tile budget:** dozens of small tiles in the window atlas instead of a few large ones;
  packing stays sticky.

## Steps

1. Mod: button discovery and per-button tiles for `TopBar` only; `vr dump` lists the buttons.
2. Plugin: group textures and one flat quad per group; ray → button → mouse. Check clicks,
   hover and tooltips match the flat game.
3. Cylinder layers and the controller arc.
4. Handles in arrange mode; saving.
5. Block bar (changing contents), then the level editor window's tool rows.

## Fanned in the game itself (`vr fan on`)

Second approach, being tried flat first: `VrFanUi` moves Besiege's own buttons into fans on the
screen, so the menu capture shows them already arranged. Every button and block is turned so its
up points away from the arcs' centre, as it will stand around a controller. Top bar, from the
top of the screen: tools (move, rotate, mirror, key mapper, skins, symmetry), whose drop-downs
open outwards; then save, load, undo, redo, delete, more, info; then play, time, reset camera,
settings, home, which is all a simulation shows, so nothing moves when one starts. Each row keeps
its own arc. Block bar, from the bottom: categories on an inner arc, the category's blocks on arcs
above it, seven to an arc.

Every toolbar button and category sits on a rectangle with rounded corners, one size for the
whole top bar (the time slider keeps its width) and one for the categories, in the play button's
backing material; the game's own square backings (play, home, the selected tool's red, the
selected category's black, the selected block's red) are drawn in that shape instead. Blocks have
none unless selected. The skin tab stays on the selected block, the search box beside the search
button, tips turn with their button or block and draw over the blocks, the toggles and info
panels draw and take clicks over the buttons they open across, the settings panel stays
at the right edge.

Opening a drop-down outwards mirrors each of its parts about the button's centre in the button's
own frame, each by its own rectangle: nothing is turned, and only plain backings change length.
These moves, and the others made only for drawing, are undone after every camera has drawn
(`AfterDraw`) with their colliders left where they were drawn, or around each camera's render for
parts the game places late; more and info stay upright for the game and are turned only while
drawn. What the game does that this has to undo is in the shared notes (`notes/20`, "Moving the
toolbars' buttons yourself").

In the headset the button under the pointer rises a little off its bar, and every open popup
and tip (tool options, symmetry, toggles, info, settings, the skins panel, tooltips) a little
more: `VrFanUi.FindRaised` names them after each interface render, `VrRig.RenderRaised` draws
each alone over black into a picture of its own and leaves it out of its bar's picture, and the
plugin shows each as its own blended quad in front of the bar (`n`'s `,L,P`; black is made
see-through when the tile is cut out).
