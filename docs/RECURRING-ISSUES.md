# Recurring issues: check on the G2 (2026-12-16)

Issues the user raised in at least two of their last ten messages (2026-12 G2 test rounds, up to
the merge into `main` after `9190393`). Each one was "fixed" at least once and came back or needed
more work, so check each on the G2 before calling it done. Tick a box only after a G2 check.

- [ ] **Paint tool's "skin blocks" list** (raised 5 times). It didn't show, then did show but its
  skins couldn't be clicked (hit boxes off), then the page buttons couldn't be clicked. Now: moved
  as one transform, twice as large, pages work on Monado (`cb9c69d`). Check: it opens, every skin
  and both page arrows click, on the left controller's dock.
- [ ] **Block bar's skin picker** (raised 4 times). Ballast's bottom-left skin showed as a
  see-through hole; the picker shifted sideways when hovering the default skin or the outer
  columns; stray pieces and a second page number on later pages; the closed tab stood askew over
  the tile. Now: solid key, measured at rest, silhouettes shrunk, tab turned with the tile and 4 px
  above it. Check: Ballast and Log, pages 1-3, hover every column, closed tab.
- [ ] **Symmetry tool's sub-menu** (raised 3 times). The middle top icon was offset; the three
  top toggles couldn't be clicked; off toggles showed black; the set-pivot tip moved the panel;
  it should sit centred, flush above its button. In the last round: "not showing its pop-up
  correctly now, it was before". Not reproduced on Monado (same rectangle in `1fe6e70`,
  `cb9c69d` and `9190393`). **Open: needs the user's description.**
- [ ] **Ruler on number fields: looks** (raised 3 times). Ticks faded to black instead of clear;
  the base line didn't fade; the line ran past the end ticks; the corners at the end ticks were
  open. Should look the same on every field, only range, marks and snaps differ.
- [ ] **Ruler on number fields: jumps** (raised 3 times). The box and text jumped while dragging
  (translate, rotate), then a small jump between the press and the drag start. The level editor's
  translate ruler stopped at 0.25 instead of matching the blocks' translate steps.
- [ ] **God tool icons** (raised 3 times). Use the user's four PNGs, then 1.5x, then 2x. Now 2.6
  (twice the 1.3 that matched Besiege's glyphs). Check the size looks right; also that the lower
  row of the VR GOD group clicks.
- [ ] **Swords god tool** (raised 2 times). The bats became swords (`Props/Sword`). Check grip,
  direction and hits on the G2.
- [ ] **"Modify pack settings"** (raised 2 times). It did nothing, then the window opened without
  the room round it that other important windows have; tips should rise cropped, on the dark card.
  Check the window and its tips.
- [ ] **Controllers on the title** (raised 2 times). Black, then "darker but not black, buttons
  still visible". Now unlit, texture darkened to 0.55. Check readability.
- [ ] **World size and zoom on Y + right stick** (raised 2 times). Sideways sizes the world
  (stereo only), up and down zooms; a dial for each. Check both dials and that the head doesn't
  move.
- [ ] **SteamVR crash** (raised 2 times, in a row). SteamVR crashed again; the user suspects camera
  passthrough. Not investigated in the mod. G2 findings belong in `HP-Reverb-G2-V2-on-Linux`.

## Recheck on Monado (2026-12-16)

- Paint list: opens whole, pages turn by a real mouse click on Next. The Next arrow, while hovered,
  is drawn cut to a corner fragment (fine unhovered).
- Skin picker: Log pages 1-2 and Ballast page 1 clean, Ballast's black skin solid; hovering the
  default and right columns leaves the picker's rectangle unchanged; closed tab sits on its tile.
- Symmetry: the popup's picture is 448 px tall with the panel only in its top ~260 px, so grown from
  its bottom edge the panel stands well above its button and over the block bar, not flush. Same in
  `cb9c69d`; the translate popup is flush.
- Ruler: ends at its end ticks, corners closed, same look on rotation and translate fields; the
  popup holds its rectangle through press and drag; the level editor's position snap goes to 0.01.
- God icons were drawn at the template's size, not 2x: the button's ScaleOnMouseOver (objToScale is
  the icon) eased them back every frame. Fixed in VrGodButtons (all four rest sizes grown); lower
  row takes real clicks.
- Swords show in both hands. Pack settings window opens alone, modal; a newly hovered icon's tip
  shares its picture with the previous one for the second or so that one fades.
- Title controllers dark grey, visible on black. Y + stick: WORLD SIZE and ZOOM dials both show.
- Fixed after the recheck: symmetry's options were measured with their `BLUR` quad (397 px round a
  260 px panel); every measure now leaves blur quads out and the panel stands flush on its button.
  The "cut" Next arrow was the plugin's cursor, a filled 12 mm square, over the thin arrow; the
  cursor is now two thin rings round a clear middle about 9 mm across.

## Fixes after the 2026-12-17 report

- Tools bar band and the level editor window's missing header: the skin pack window's depth-mask
  cut (fda89e8) was applied to every menu; it is that window's only now.
- Close crosses on the title: options 2x, mod list 1.3x, the achievements' as it was; all four rest
  sizes of their ScaleOnMouseOver grown. The mod list and title options are now counted as windows
  (their pane names, `Mod_List` and `Title_OptionsMenu`, were never matched).
- Pack window list: drags (list and handle); its tips rise one at a time, each on a card the size
  of its own background.
- Block bar skin list: a click on a tool under it (info) presses the tool and closes the list
  (plugin bit 19). Needs the new plugin; checked with `BESIEGEVR_TEST_OFFSKINS`, not with real rays.
- God icons 1.95 (1.5 times the 1.3 that matched Besiege's glyphs).
- Meteor and sun: a ring and cross on the ground where they will land, while simulating.
- Ruler: the mirror move is held for the drag; its rectangle is the same on every frame of a drag
  (translate, rotate, block mapper).

## Fixes after the second 2026-12-17 report

- Title MODS cut on the left when grown: the corner menus keep room for each button at its own
  hover size (MODS grows 1.1 times, the cog and cross 1.4).
- Mod list's border: its 40 px margin of translucent floor is gone; its own card is the window.
- Swords flung the starting block: made at the origin and swept to the hand; now placed outright
  (`BESIEGEVR_TEST_GOD=bats`: the starting block stays at speed 0).
- Meteors land about 70 degrees steep, side, height, time and climb random, along a dashed line.
- God icons 1.56 (1.2 times the 1.3 that matched Besiege's glyphs): asked for 2, then 1.5, then 1.2.
- Block bar skin picker shown 3.2 times its size, as the Paint tool's list.

## Fixes after the third 2026-12-17 report

- Title mod list, achievements and options: straight ahead of the head at eye height, upright, facing
  it (the mod list was raised to the logo and leant back; all stood off to the side under the logo).
- Wind god tool: the level editor's Wind object's dust and twirls blow along the ray.
- Meteor's dashed line half as wide and fainter.
- Level object mapper: toggles drawn through its stencil mask rose as empty black cards on hover; they
  are not raised now, and Besiege's own hover shows in place.
- Block skin list: a click on its own block closes it again (closed at the press, the release reopened it).


## Fixes after the fourth 2026-12-17 report

- Title windows (mod list, achievements, options) again: towards the logo and the planet, at eye
  height, upright (straight ahead of the head, they opened wherever the head looked). Third time this
  placement came up.
- Wind god tool: smaller specks and one group of the Wind object's three twirls at its proportions
  (four small rolled groups were not seen).
- Ruler drag on a value box scrolled the modify window's list; a press on a value box never scrolls
  now (every `VrDragScroll` list: block and level object mappers, level settings, options). Not
  reproduced on Monado: the simulated hand holds the mouse, so no XTest drag moved a list at all.
- Level object sliders showed no line: the line's tint is lightened while VR runs.
- Block skin list covered its block's icon in the headset; it now stands wholly above the block.
  Second report of the skin list and its block.

## Fixes after the fifth 2026-12-17 report

- Modify window of a level object scrolled into empty space above its rows: only a list that fits its
  window (the hut's, range -2), dragged by `VrDragScroll`, which did not ask Besiege's own question
  (`UIScrollbar.Update` scrolls only while `contentSize` is at least the mask's height). A list that fits
  no longer drags; a long one (a sword knight's, range 3.9) scrolls as before.
- Level objects' rotation boxes (`Rotate/RotX/Y/ZHolder`) had no ruler line and fell back to round
  numbers over -1000..1000: they now have marks every 45 degrees from -360 to 360 (`* /` lines in
  `Rulers/level-objects.txt`).
- Important windows' corner crosses against the title's (mod list, options, about 3 cm): level
  settings' (a red "X" TextMesh, no collider) and the file browser's were half that, the skin pack
  window's four fifths; each is grown to match. The store announcement's matched already.

## Fixes after the sixth 2026-12-17 report

- Level settings' close cross did not grow or rise on hover: it was a bare text with no collider. It
  is made a button while VR runs (collider, Besiege's hover scaler, its click handed to the window's
  backdrop). Second report about these crosses.
- Wind god tool: the twirls are stretched from the hand to where the wind ends and fade in and out
  from the hand at the wind's speed; the dust is sparser and dies where the wind ends. Third report
  about the wind's look.
- README cut to the size of the other Besiege mods' READMEs.

## Fixes after the seventh 2026-12-17 report

- Sun god tool: the beam comes down from 2500 units and fades out upwards, so it seems to come from
  space and has no visible top end.
- Meteor god tool: it burns on the way down (flames, smoke trail, embers from Besiege's own particle
  materials), glowing magma veins on the rock, a white-hot to red trail. First report about the meteor's look.

## Fixes after the eighth 2026-12-17 report

- Meteor: mass back to 400, a little bounce, smooth at a small time scale (interpolated), its dashed
  line only ahead of it, and a meteor for every pull of the trigger. Second report about the meteor.
- Wind dust fades in and out over each speck's flight. Fourth report about the wind's look.
- Sun beam from one point in space.

## Fixes after the ninth 2026-12-17 report

- Sun beam straight down again. Third report about the sun beam.
- Controller rays fade out after 0.6 m, like SteamVR's; the cursor still marks menus.
- Wind dust grows from the hand when the wind starts, and a stopped wind's specks fly on. Fifth
  report about the wind's look.
- The view is free of Besiege's camera by default (no following the machine); a middle click ties it,
  the recentre hold frees it; the right stick turns in place while free.

## Fixes after the tenth 2026-12-17 report

- Controller rays 3 m long before they fade out (0.6 m was too short).
- Wind specks smaller and fainter, nearer the Wind object's. Sixth report about the wind's look.
- Sound heard from the player's head, not from Besiege's camera.

## Fixes after the eleventh 2026-12-17 report

- Meteors stay in the level until the simulation stops (they vanished 6 s after landing).
- The sun beam is heard: a deep hum and a roar where it lands.
- SteamVR's binding screen and "show bindings on controller" name what each control does now, per hand.
- `tools/try-update.sh`: an update to try in the game, unpacked into a scratch folder.

## Fixes after the twelfth 2026-12-17 report

- The update window: heading and line one size in grey, the three buttons larger, white, growing and red
  under the pointer; "Please restart Besiege to apply the update."
- SteamVR still showed `click`, `move`, `arrange`: it shows action names, not their labels. The actions
  are renamed after what they do. Second report about SteamVR's binding text. Saved SteamVR bindings for
  Besiege reset once; on the G2 bind the menu button to Close again.
- The renamed actions read as long sentences in SteamVR's callouts: shortened to `click_use`,
  `delete_time_knob`, `turn_walk`, `play`, `rotate_resize`, `menu_back`, `focus_recenter`. Third report.
- B and Y both read `rotate_resize`: one action served both hands. Each hand now has its own action
  where the jobs differ (`rotate` / `resize`, `turn` / `walk`, `delete` / `time_knob`...). Fourth report.
- Names with dashes for spaces and after each control's job (`click`, `simulation`, `timescale`,
  `rotate-object`, `hold-size-zoom`), following the pointing hand from settings.txt; buttons without a job
  are no longer bound, so SteamVR shows nothing on them. Fifth report.
