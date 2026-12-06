# Next tasks (December 2026)

Tasks from the G2 tests of commit `6dd39ca`. Done and merged (December 2026): 2 (other hand's ray), 3
(block cards), 4 (settings fold-out, bars apart), 5 and 10 (win screen), 6 (horizon haze). Open: 1, 7, 8, 9, 11.
Each section is a brief one session can start from alone. Delete this file once all six are done.

## Rules every task shares

- Start from `6dd39ca` (branch `fan-menus`). Read [AGENTS.md](../AGENTS.md) first, and the shared
  notes in `~/Downloads/Github_codes/Besiege-Modding-AI-notes` (`notes/INDEX.md`). Write what
  you learn about the game back there; mod-specific detail goes to AGENTS.md or
  [MODDING-NOTES.md](MODDING-NOTES.md).
- C# 4 only, built with Besiege's compiler: run `./tools/verify-build.sh` after every `.cs` edit.
- Test under Monado's simulated headset ([TESTING.md](TESTING.md)). Never start SteamVR on the
  headset. Kill only test games (their environment has `BESIEGEVR_RUNTIME`). Never use
  `pkill -f` or `pgrep -f`. Never overwrite the installed `libbesiegevr.so` while a game runs.
- **One game folder, one Monado.** `tools/install.sh` puts the build into the single game
  install. Sessions may write code side by side in their own worktrees, but only one may
  install and test at a time: wrap install and test in
  `flock /tmp/besiegevr-game.lock <command>`.
- Back up `~/.config/besiege-vr/*.txt` before a test and put them back after. Stop Monado after:
  `systemctl --user stop monado.service; systemctl --user start monado.socket`, then
  `systemctl --user unset-environment SIMULATED_ENABLE XRT_COMPOSITOR_FORCE_XCB XRT_COMPOSITOR_NULL XRT_COMPOSITOR_DEFAULT_FRAMERATE`.
- Commit only when the user asks. Each task ends on a branch of its own, tested on Monado, for
  the user to try on the G2.
- Change one thing at a time, and get it tested on the G2 before the next change. Batching
  changes is how the last stutter round broke the view.

Files the tasks share, so merge in this order and expect conflicts in these files:
`plugin/src/xr_core.cpp` (tasks 2, 3, 4, 5) and `VrRig.cs` (tasks 1, 2, 3).

| # | Task | Model | Mostly in |
|---|------|-------|-----------|
| 6 | Horizon fog on the islands | Sonnet | `VrTitleFx.cs` |
| 2 | The other hand's ray stops at objects | Sonnet | `VrRig.cs`, `VrLink.cs`, plugin `link`/`xr_core` |
| 4 | Settings fold-out always shows | Sonnet | `VrAtlas.cs`, `VrPanes.cs`, maybe `xr_core.cpp` |
| 5 | Win screen re-laid out | Sonnet | `VrPanes.cs`, `xr_core.cpp`, `VrConfetti.cs` |
| 3 | Block pop-ups cropped and placed right | Opus | `VrFanUi.cs`, `VrPreview.cs`, `xr_core.cpp` |
| 1 | Stutter | Opus | `VrRig.cs`, `VrPace.cs`, plugin |

Tasks 6, 2 and 4 are small and well bounded. Task 1 needs the strongest model and the G2.

### Later, from the G2 test of the combined build (2026-12-06)

7. **Title planets.** The main planet stays where it is and only turns; it does not move
   forward or back. The other planets circle it on orbits of their own that never cross, laid
   out roughly as Besiege's flat title screen has them (`VrTitleFx`: `PlaceExpansions`,
   `FocusPoint`, `titleShift`, the orbit ring).
8. **Island levels can't be picked at first.** On a world's islands the ray picks no level
   until it has passed over the back arrow once; after that it highlights and selects levels.
   See AGENTS.md "A world's islands are seen level" (`LevelHitBoxes`, `IslandPickCheck`,
   `TitleFar`, the cameras' `eventMask` while pointing).
9. **Rays stop at the sea.** On the islands both controllers' rays end on the sea's surface
   (`Floor` and the extended sea, `ExtendSea`), not beyond it.
10. **Win screen.** Task 5 is not in the combined build yet, and was never finished: the session
    stopped while waiting on a forced win. Finish it as task 5 describes.
11. **Achievements from a level's Home menu.** While the list is open, the win screen and the
    tools and block bars show behind it. Only the list (modal) should be drawn
    (`VrAtlas.ModalPane`, the plugin's `modalWindow`, `Canvas_Achievement_UI_List`).

---

## 1. Stutter

**Goal:** the world no longer jumps or lags a few times a second when the head moves, in the
title screen, the level editor and levels, on the G2 under SteamVR at 90 Hz.

**What is known.** Read [STUTTER.md](STUTTER.md). On the user's G2 (2026-12-05, a build after
`6dd39ca`) the headset ran 90 fps and repeated the last eyes 5-19 times every 5 s. Those repeats
are the stutter. Long frames ran 20-24 ms, with the mod's own sections only 4-7 ms of that: the
rest is Unity's main thread (rendering, or the driver blocking). Garbage collections added
occasional 15 ms spikes. GPU load was 66 % under SteamVR, against 35 % under Monado at the same
eye size. SteamVR's `xrCreateSwapchain` returned `XR_ERROR_LIMIT_REACHED` 481-831 times per
session, retried every frame.

**What was tried and broke things.** Everything is in `git stash` ("stutter work after 6dd39ca")
and `~/Downloads/Github_codes/besiegevr-after-6dd39ca.patch`. Together these made the planets and
landscape jump when the controller ray crossed between the world and a menu, and broke the
block pop-ups:
- the pose wait spinning with `sched_yield`;
- the window painted in OnPostRender and handed over at end of frame;
- camera children held unturned in the eye render;
- a per-menu redraw skip;
- swapchain back-off;
- a larger preview quad.

Do not apply the patch whole. Take pieces from it one at a time, starting with the plugin-only
swapchain back-off, and have the user test each on the G2 for the ray jump as well as stutter.

**First step, before any fix:** add a trace that logs, for ±1 s around each change of the
pointing hand between world and menu, per frame:
- the head pose id and the rendered pose id;
- the anchor;
- the main camera's world pose;
- whether `VrPointer` holds the cameras;
- the plugin's eye-quad pose.

The jump reproduces only with real controllers, so the user runs it on the G2. Also log, for
each repeated eye on the plugin side, what the frame thread was waiting on (fence, `xrWaitFrame`,
no new frame).

**Done:** repeated eyes under about 2 every 5 s on the G2 in all three scenes. No jump when the
ray crosses a menu edge. The block pop-ups look as at `6dd39ca`.

## 2. The other hand's ray stops at objects

**Goal:** the controller that is not driving the pointer draws its ray only up to the first
object it meets, as the pointing hand's ray already does (`rh=`, AGENTS.md "World pointing aims
the game's own picking").

**How:** the stash has a working version (see task 1 for where the stash is). In it:
- the plugin sends each non-pointing hand's aim pose in the pose answer, at offsets 216 and 244;
- `VrRig.WorldHit(aimLocal, aimTurn)` casts for each hand;
- the query sends both distances as `ra=left,right`;
- the plugin cuts each ray to its distance.

Port only that: `VrLink` (hand aim fields), `VrRig` (`WorldHit` per hand, `RayHit` with the
title boxes, `BuildQuery`), plugin `link.cpp`/`xr_core.cpp`, and [PROTOCOL.md](PROTOCOL.md).
Leave out everything else in the stash.

**Done:** under Monado with `BESIEGEVR_OPTIONS=test-pointer`, both rays end on the planet on the
title and on blocks in a level. On the G2, the left ray stops at objects.

## 3. Block pop-ups cropped and placed right

**Goal:** hovering a block in the block bar shows its name and info card cropped tight to what
it shows: no extra empty margin, nothing cut off. The 3D model of the block (`Model_L`/`Model_R`,
`VrPreview`) must not cover any of the text.

**Where:**
- the tips rise as raised parts of the fanned bar (`VrFanUi`: `FindRaised`, `Raised`, tips with lift 3);
- the info card is measured by `VrPanes.MeshRect`;
- the model quad is placed by the plugin from the pane's place (`BVRP`), 2 buttons wide, model
  0.7 of it (AGENTS.md "The hovered block or level object turns as a 3D model").

Find out first whether the card's rectangle is too large (the mod) or the quad is (the plugin).
`vr dump` and a screenshot of the game window show the packed rectangles. Then move the model
beside the card, or the card clear of the model, in the plugin's placement.

**Done:** on Monado, a screenshot of the window and the headset view shows the card tight
round its text, with the model clear of it. Check three blocks with long and short names.

## 4. Settings fold-out always shows

**Goal:** the thin panel the cog in the tools bar opens (`Settings`, a window of its own;
AGENTS.md "Menus dock to controllers", "The settings fold-out") always appears in the level
editor. It should stand slightly in front of the level editor's window or beside it.

**Suspected cause:** no room for it, either in the window's packing (`VrAtlas`, MaxRects: only
the largest menus shrink) or in the plugin's placement, where it lands behind the level editor's
window. Check which first: is it in `VrAtlas`'s output and in the plugin's pane list
(`vr dump`, vr.log) when it fails to show? Fix it in that place. A small depth step towards the
player over any menu it overlaps is enough in the plugin.

**Done:** in the level editor on Monado, with the level editor's window open, the fold-out
shows every time in ten opens.

## 5. Win screen re-laid out

**Goal:** when a level is won (`HUD/ZONE COMPLETE`, `WinScreen`; AGENTS.md "Besiege's win
screen is held in front of the eyes, with confetti"):
- the trumpets/flags stand at the left and right edges of the headset view, held to the head
  (VIEW space);
- everything else (the congratulation text, "Main menu", "Next zone/level") goes into one
  smaller rectangular panel. It appears in the middle of the view when the level is won, then
  stays fixed in space (LOCAL), not on the head.

**How:** split the win screen into panes in `VrPanes`. Find its children's names with
`BESIEGEVR_DUMP_TREE=ZONE COMPLETE`. Report the trumpets as two view-fixed panes and the rest as
one panel. In the plugin, place the panel once in front of the head when it first shows, like
`placeFixed`. Its buttons must still take the ray. Keep the confetti.

**Done:** on Monado, winning a level shows trumpets at the view's edges and a panel that stays
put when the simulated head turns (`test-sway` exists in the stash if needed). Its buttons work.

## 6. Horizon fog on the islands

**Goal:** in every world's island view (`LevelSelect*` scenes), the line where the sea meets the
sky is softened by haze, not a sharp edge.

**Where:**
- `VrTitleFx` already extends the sea (`ExtendSea`, a copy twelve times as wide) and reaches it
  with the eyes' far plane (`SeaReach`);
- Krolmar's own `FOG SPHERE` and `Hidden/FogVolume` are hidden there because they filled the sky
  cyan (AGENTS.md "A world's islands are seen level").

Add a haze of the mod's own:
- a ring or band mesh at the far edge, fading from the sky's colour to clear, drawn by the
  islands' camera;
- or Unity fog (`RenderSettings.fog`, linear, starting well beyond the islands) with the colour
  taken from the sky.

Whichever you use, it is put back when the scene is left. Check each world (every `LevelSelect*` scene) for its
sky colour.

**Done:** screenshots of the headset view in each world show a soft horizon. The islands
themselves are not fogged, and the title screen is unchanged.
