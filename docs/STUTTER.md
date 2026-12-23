# The world stutters when the head moves

Reported on the HP Reverb G2 under SteamVR (NVIDIA, Linux, 90 Hz): when the head moves, the
landscape lags or jumps behind a few times per second. Menus are not reported to stutter.
Nothing below is confirmed on the headset yet. Each cause has a way to test it and a fix to
try. Read [AGENTS.md](../AGENTS.md) first ("The eyes are quads", "The frame is handed over on
the render thread", "The game is held to the headset's frame rate").

## How a picture reaches the headset

1. The plugin's frame thread runs the OpenXR loop (`xr_core.cpp`) at the headset's rate. It
   predicts the head pose for the display time and publishes it with an id.
2. The mod polls that pose at the start of a game frame (`VrLink`), renders both eyes at end of
   frame with the game's own cameras (`VrRig.RenderEyes`), and hands them over with the pose id
   they were rendered at (`renderedPoseId`, `VrNative.EyesDrawn`).
3. On Unity's render thread the plugin blits the back buffer into one of three textures and
   fences it. The frame thread takes the newest one, waits on its fence on the GPU, and copies
   the eyes into the swapchains. With nothing new, it submits the last eyes again.
4. Each eye is a **quad layer** 50 m out that fills the frustum it was rendered with. The runtime
   places quads by the *current* head pose every display frame, which corrects rotation only.
   A projection layer is not reprojected by SteamVR on NVIDIA/Linux (frozen eyes moved with the
   head, `vr freeze`), which is why quads are used.

The plugin's stats line in `~/.config/besiege-vr/vr.log`, every 5 s, is the main measurement:

```
[vr] 60 headset fps, 0 missed, slowest pass 8.3 ms (...), 41 game fps, ..., pose age 2.4 frames
     (predicted 17 ms ahead), ..., handed over 240 (35 replaced unshown), ...
```

- **headset fps / missed**: the OpenXR loop. Missed frames are judder of the whole view, menus
  included.
- **game fps**: eyes handed over per second.
- **pose age**: display frames between the pose the eyes were rendered at and their display.
- **replaced unshown**: eyes handed over and replaced by newer ones before any display frame
  showed them. Frames arrived bunched, not evenly.

On Monado (60 Hz, the simulated headset) the level showed 40-47 game fps, a pose age of 2-3
frames and 12-18 % of frames replaced unshown. No log from the G2 at 90 Hz has been kept.

The mod's `vr stats` (with `BESIEGEVR_STATS_EVERY`) adds a `stats frames:` line: the shortest and
longest frame, frames over 1.5 times the target, garbage collections and the heap. With
`BESIEGEVR_PROFILE=1` every frame over 1.5 times the target is logged as `spike:` with the mod's
sections over 1 ms in it and whether a collection ran (the first 200), and each section in the
stats shows the kilobytes it allocated a frame (`fan.apply=2.80/13k`). Sections timed from camera
callbacks (`fan.prerender`) count whatever the game allocated since the last mark, so their
kilobytes mean little.

## Likely causes, most likely first

### 1. The game runs a little below the headset's rate

`VrPace` sets `Application.targetFrameRate` to the headset's rate with vsync off. It halves the
rate only below 60 % of it (`KeepUp`). A game at 80-88 fps on a 90 Hz headset shows some frames
twice, a few to ten times a second. Rotation is reprojected, so turning the head looks smooth.
**Head translation is not**: each repeated frame stays where the head was, then jumps. That
matches "a few times per second, when the head moves".

- *Test:* compare game fps with headset fps in vr.log while it stutters. Try `vr framerate half`
  (every frame shown exactly twice). If the stutter turns into a steady double image, this is it.
- *Fix to try:* pace the game from the plugin's `xrWaitFrame` instead of `targetFrameRate`. The
  mod would wait (or skip rendering eyes) until the plugin signals the next display frame, so each
  game frame maps to one display frame. A softer version: when game fps is between about 75 and
  95 % of the rate, lower `targetFrameRate` to a divisor-friendly value, or render eyes only on
  every second frame.

### 2. Unity's frame pacing is uneven

With vsync off, `targetFrameRate` sleeps to the target with coarse granularity on Linux. The
average is right but frame times vary by a few milliseconds, so frames bunch ("replaced
unshown") and leave gaps.

- *Test:* log `Time.unscaledDeltaTime` per frame for a few seconds (min, max, spread) next to
  the plugin's "replaced unshown".
- *Fix to try:* the same as 1, pacing from the plugin. Or set `targetFrameRate` a little above
  the headset's rate and let the plugin's newest-frame choice absorb the extra frames.

### 3. Periodic work in the mod (hitches at 2-4 Hz) (fixed)

The scene searches below now run only when a window opens or closes, in a new scene, or every
few seconds at most (AGENTS.md, "No periodic searches of the scene").

Several scans run on a timer instead of every frame, and they are expensive (`FindObjectsOfType`,
`GameObject.Find`, `GetComponentsInChildren`):

- `VrFanUi`: toolbar buttons and the hovered menu's buttons, rescanned twice a second
  (`FindMenuHover`, button scans);
- `VrPanes`: root menus every 0.25 s (`nextRootScan`), title tooltips, backdrops;
- `VrTitleFx`: `NearestWorldMetres` every 0.25 s, backdrop scan, hit boxes;
- `VrRig`: title and island lookups.

A 5-15 ms spike two to four times a second would look exactly like the report.

- *Test:* log any frame longer than 1.5 times the target with the scans that ran in it, or
  time each scan with `System.Diagnostics.Stopwatch`. That class is not in the loader's way any
  more: the mod is not loaded by Besiege's loader. Spread the scans over different frames
  (offset timers) and see if the spikes follow.
- *Fix to try:* cache results, invalidate on scene change or when an object is destroyed, and
  spread the remaining scans so no two run in the same frame.

### 4. Garbage collection pauses (measured, mostly fixed)

Measured on Monado in Cottage: the mod allocated about 0.4 MB a frame, the collector ran six or
seven times in 5 s, and each run stopped the game for 10-15 ms (`spike: ..., garbage collected`).
Most of it was Unity's `name` (a new string from native memory on every read; the fan read
hundreds a frame, and `Find` walked the whole block bar by name twice a frame for the search field
and skin picker), `foreach` over a `Transform` (an enumerator object per loop),
`GetComponentsInChildren` arrays, and log strings formatted before the check that drops them.
Names are now kept (`VrName`), the block bar's lookups kept (`FindKept`), child loops use
`GetChild`, and the hot `GetComponentsInChildren` calls fill kept lists. After: one or two
collections in 5 s.

Unity 5.4's Mono uses the Boehm collector: stop-the-world and not generational. The mod
allocates every frame: the pane report string (`n=...` for every menu), `GetComponentsInChildren`
arrays, lists in `VrPanes`/`VrFanUi`, string concatenation in logs. Collections then pause the
game for several milliseconds, as often as the allocation rate demands.

- *Test:* log `System.GC.CollectionCount(0)` each frame. A collection in a long frame is the
  answer. Watch the heap (`GC.GetTotalMemory(false)`) for a sawtooth.
- *Fix to try:* reuse buffers (a `StringBuilder` kept between frames for the report,
  `GetComponentsInChildren(list)` overloads, no LINQ, no closures per frame).

### 5. Pose prediction and pose age vary

The eyes are rendered at a pose predicted for one time and shown at another. Quads correct the
rotation difference, but the position error is what the head moved in between. With a pose age
that varies (2 to 5 frames on Monado), the position error varies from frame to frame, which
shows as a positional jitter.

- *Test:* the pose age in vr.log, and its spread (add min and max to the stats).
- *Fix to try:* predict to the time the eyes will actually be shown (pose age × period, measured)
  rather than the next display time; `latency-ms` in `BESIEGEVR_OPTIONS` shifts the prediction.
  `latency-ms=-2` was tried earlier against the projection-layer problem and did not help with
  *that*.

### 6. The compositor misses frames (whole view judders)

SteamVR on NVIDIA/Linux has no async reprojection. If the game and the plugin's copies take the
GPU when the compositor needs it, the compositor misses frames and everything judders, menus
too.

- *Test:* "missed" in vr.log, SteamVR's own frame timing (`vrcompositor.txt`, the SteamVR
  frame timing graph).
- *Fix to try:* lower "Render resolution" in the VR MOD tab (`eyeScale`); `menuBlur false`;
  fewer menus open.

### 7. Render-thread stalls

The render event blits the back buffer and creates a fence (under 1 ms measured). The
all-black test reads a 24 × 24 sample of each menu back to the CPU. If that readback waits on
the GPU, the render thread stalls and Unity's next frame starts late.

- *Test:* time the render event and the readback (stats: "grab", "menus").
- *Fix to try:* read the samples back through a PBO a frame later (the menu path already maps a
  PBO), never with a synchronous `glReadPixels` on the current frame.

### 8. The mod's frame takes most of the frame, and sometimes stretches

The spike log shows a second kind of long frame, the commoner one on Monado: no collection, but
every section of the mod two to three times its usual length at once (fan placement 10 ms instead
of 4, eyes 7 instead of 3), the frame 30-45 ms. The CPU held 4.1 GHz and was three quarters idle,
so it is not the clock. Most likely the main thread waits on Unity's render thread in calls that
sync with it, while the GPU is busy with the eyes, the interface renders and Monado's compositor.
On a normal frame the mod takes 10-13 ms of a 17-19 ms frame (fan placement ~3, eyes ~3, the
interface ~2.2 a frame at uirate 2, menu search ~1), which is more than a 90 Hz frame on its own:
on the G2 the game cannot reach 90 and runs between 45 and 90 (cause 1).

- *Test:* on the G2, `BESIEGEVR_PROFILE=1` and the `spike:` lines; whether the stretched frames
  follow the interface frames (uirate 2) or the eyes.
- *Fix to try:* less per-frame work (the fan's placement cached per part, the interface drawn
  less often), and `vr framerate half` while the game cannot hold the headset's rate.

### 9. Sleeping cores (measured on the shelved patch, not fixed here)

Measured during the stutter round after `6dd39ca` (the work now in `git stash`, "stutter work after
6dd39ca"). The commonest long frame (cause 8) was every section of the mod two to three times its
usual length, on the CPU the whole time: the main thread's scheduler times
(`/proc/thread-self/schedstat`) showed it running, not queued and not blocked, for 20 of a 21 ms
eye render. Not the GPU (P0, 1556 MHz, 20-35 % busy), not the swap (glXSwapBuffers through
Xwayland 0.27 ms on average), not the plugin (with it taking no eyes the long frames stayed), not
NVIDIA's frame queue or vblank (`__GL_MaxFramesAllowed`, `__GL_SYNC_TO_VBLANK`: no change).
Uncapped (210 fps) or capped at 180 the eyes took 1.6 ms instead of 2.5 and only 13 frames in 50 s
ran long against ~110. The difference is the sleep between frames: 3-4 ms idle lets the core into
C8-C10 (200-890 µs to wake, caches flushed; the test machine's i5-8600K, intel_pstate powersave),
and the next frame runs cold.

The fix there: the game waits for the plugin's next pose after handing over (`bvr_wait_pose`,
`Link::waitForPose`), spinning with `sched_yield`; half a core while VR runs. Sleeping until 2 ms
before the pose and spinning after brought most of it back (90 repeats against 17).

Monado, 90 Hz, Cottage, eyes 2332 × 2284 (the G2's), 50 s:

| Pacing | Game fps | Long frames | Headset frames repeating the last eyes | Pose age |
| --- | --- | --- | --- | --- |
| Unity's cap (at `6dd39ca`) | 87 | ~110 | 288 | 2.3 |
| plugin pose, sleeping wait | 88 | 102-139 | 122-182 | 2.0 |
| plugin pose, spinning wait | 90.0 | 12-27 | 17-30 | 2.0 |
| the same, eyes handed over the frame they are rendered | 90.0 | 12-19 | 26-30 | 1.0 |
| uncapped | 211 | 13 | 12 | 1.1 |
| **Unity's cap, `65cab0a` (now)** | **81-83** | **~175** | **~400** | **2.3** |

## Where things stand (2026-12-06, commit `65cab0a`)

### The rollback was mostly the wrong suspect

The shelved patch was rolled back because the planets and the landscape jumped whenever the
controller ray crossed between the world and a menu. The patch also sent the other hand's aim with
`kFlagRightAim = 256`, which is **bit 8**. Bits 8-15 of the pose answer's flags carry the runtime's
recentre count, and the mod recentres whenever that count changes. So every time the right ray
went onto a menu or off it, the mod recentred: that is the jump. The task 2 rework uses bits 16 and
17 (`65cab0a` and earlier), so that bug is gone. The pacing and drawing pieces were rolled back with
it but were not shown to cause the jump. The block pop-ups are a separate breakage: the
end-of-frame hand-over painted the window with the next frame's atlas against this frame's crops.

### Measured now

Same test as the table above (`BESIEGEVR_OPTIONS="no-controllers eye-size=2332x2284"`,
`BESIEGEVR_PROFILE=1`, Cottage, 60 s): the game at 81-83 fps of 90, about 40 repeated eyes every
5 s, 1-3 missed headset frames every 5 s, pose age 2.3. Worse than the same pacing at `6dd39ca` (87
fps, 288 repeats in 50 s). The mod's main thread, ms a frame on average:

| Section | ms | Note |
| --- | --- | --- |
| `fan.apply` (placing the fanned bars) | 2.4 | `fa.hidebg` 0.45, `fa.backings` 0.45, `fa.fan` 0.37, `fa.tips` 0.3, `fa.popups` 0.3 |
| `eyes` | 2.3 | |
| interface drawing (`ui.apart`) | 3.2 every second frame | 1.3-1.6 on average; none of it needed while the bars stand still |
| `d.hud` (finding the HUD's menus) | 0.8 | 16 kB of garbage a frame |
| `ui.findraised` | 0.3 | |

Frames 10.7-38.3 ms, 53 over 1.5 times the target in 15 s, 7 garbage collections in 15 s, heap 39
MB. All 200 logged spikes have every section two to three times its usual length at once, with no
collection in them: cause 9's pattern.

### What can be improved, by expected gain

1. **Pace from the plugin with a spinning wait** (cause 9; *in the shelved patch*: `bvr_wait_pose`,
   `Link::waitForPose`, `VrPace` modes auto/full/half/cap/off, `VrOptionsTab` "HEADSET, LESS
   CPU"). Repeats 288 → 17-30 in 50 s on Monado: by far the largest measured gain. Costs half a core.
   Bring it back first, alone, without the other hand's ray parts.
2. **Draw the interface only when it can have changed** (*in the shelved patch*: `UiNeeded`,
   `UiSignature`, `UiRefresh`, `BESIEGEVR_UI_CHECK`). 3.2 ms every second frame, about twice a second
   with the bars still. The alternating long frames are also what makes the level editor miss about
   4 % of its display frames.
3. **Swapchain back-off** (*in the shelved patch*, plugin only: `kRetryFrames`, `forgetOldPanes` at
   the limit). Matters on the G2 only: SteamVR refused `xrCreateSwapchain` 481-831 times a session,
   each retried every frame. Low risk.
4. **Hand the eyes over the frame they are rendered** (*in the shelved patch*, `VrRig.HandOver`, but
   it broke the block pop-ups). Pose age 2 → 1, about 11 ms less latency at 90 Hz. Needs a design
   that keeps the window's atlas and its crops from the same frame: paint the window as now and
   hand the eyes over early, or carry the atlas with the frame it was packed for.
5. **Cut the HUD search's cost and garbage** (`d.hud` 0.8 ms, 16 kB a frame; *partly in the shelved
   patch*: `MeshRect`'s `wholeAt` saved 0.8 ms on the invisible win screen, measured before the win
   panel was rebuilt, so check it against `WinParts` and the new measuring).
6. **Fan placement** (2.4 ms; *only 0.3 ms of it in the shelved patch*: set mesh, material and place
   only when changed). The rest, caching each button's placement until Besiege moves it, is not
   done anywhere.
7. **Garbage** (7 collections in 15 s, 10-15 ms each). Not in the shelved patch beyond the
   `BESIEGEVR_PROFILE=alloc` split. Largest makers now: `d.hud` 16 kB, `fa.fan` 12 kB, `fa.tips`
   10 kB, `ui.apart` 10 kB a frame.
8. **Per-menu redraw skip** (*in the shelved patch*, `ApartUnchanged`, 4 → 1.1 ms a drawing). Broke
   the block pop-ups once; after 2, and alone.

Not stutter but in the same patch: camera children held unturned (`camHeld`), the model preview
drawn after the rays, the space world's sun haze, task 11's achievements fix. See
[NEXT-TASKS.md](NEXT-TASKS.md), "Shelved after `6dd39ca`".

The G2 differs from Monado where it matters: GPU load 66 % under SteamVR against 35 % under Monado
at the same eye size, and no async reprojection. Every step above still needs its G2 test, one at
a time, for the ray crossing a menu and the block pop-ups as well as the stutter.

## Fixed after a G2 session (2026-12-23)

The first profiled log from the G2 (Misty Mountain, SteamVR, 90 Hz) showed 27-45 game fps, `held to 22
fps` or `15 fps` in 11 of 37 samples, and 50-75 ms frames at each window. Two causes, both the mod's:

- `VrPace` took the runtime's display period for the headset's rate; SteamVR doubles or triples it
  while frames are missed. Now the highest rate of the last 10 s counts.
- Ten scene searches ran in the frame a window opened or closed, and two (scroll lists, handles) met
  in one frame every 4 s. Now one shared search (`VrSceneScan`).

Monado at 90 Hz, eyes 2332 x 2284, Misty Mountain, 5 s samples after the first:

| | Before | After |
| --- | --- | --- |
| Game fps, periods as SteamVR gives them (`BESIEGEVR_TEST_RATE=1`) | 68-70 | 83-85 |
| Game fps, true periods | 80-86 | 81-84 |
| Longest frame in a sample with the Home menu opening or closing | 71-94 ms | 21-38 ms |
| Longest frame in a sample without | 31-42 ms | 20-32 ms |

Not measured on the G2 yet. There the mod alone takes about 11.5 ms a frame while simulating (eyes
7-8.5 ms), so 90 fps is out of reach in that level and an even 45 is the aim.

## What to do first

1. Play a level on the G2 with the stutter showing, then copy `~/.config/besiege-vr/vr.log` and
   `Player.log`. Compare game fps with headset fps, and check "replaced unshown", "missed" and
   pose age.
2. If game fps is just under the headset's rate: try `vr framerate half`, then build cause 1's
   fix.
3. If game fps is at the rate but frames are long now and then: add the frame-time spike log
   (causes 3 and 4) and find what runs in the long frames.
4. If "missed" is high: cause 6.

## Done so far

- Eyes are quads so that rotation is reprojected ("The eyes are quads", AGENTS.md).
- The frame is handed over on the render thread; the OpenXR loop never waits on the game.
- `VrPace` holds the game to the headset's rate and halves it below 60 %.
- The eyes are never rendered above the headset's recommended size, and the player can lower it
  ("Render resolution").
- Scene searches no longer run on timers; the mod's garbage cut from ~0.4 MB to well under
  0.1 MB a frame (collections from six or seven in 5 s to one or two).
- Fan placement cut from 4.2 to about 2.7 ms a frame, the interface render from 5.6 to 4.4 ms
  (the whole-interface picture is skipped when every menu is drawn apart).
