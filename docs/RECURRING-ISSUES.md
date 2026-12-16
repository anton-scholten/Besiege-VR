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
