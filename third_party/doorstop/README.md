# UnityDoorstop

`libdoorstop.so` and `run_besiegevr.sh` start Besiege with Besiege VR's loader
(`loader/Loader.cs`) on Linux. Doorstop is preloaded into the game (`LD_PRELOAD`) and runs
the assembly named by `target_assembly` before any of the game's own code.

- Project: [NeighTools/UnityDoorstop](https://github.com/NeighTools/UnityDoorstop), LGPL-2.1.
- Version 4.6.0, taken unchanged from the BepInEx 5.4.23.6 Linux x64 release
  (`BepInEx_linux_x64_5.4.23.6.zip`): `libdoorstop.so` sha256
  `42287f4b8a3a3607f5e7f026657d022da69bc678385986bace3d7c4979321edf`.
- `run_besiegevr.sh` is that release's `run_bepinex.sh` with a new header,
  `target_assembly="BesiegeVR/BesiegeVR.Loader.dll"`, and a `GLIBC_TUNABLES` export before
  the script proper: Unity 5.4's allocator crashes when glibc spreads it over more than five
  4 GB address windows, which the in-game OpenXR plugin caused (docs/MODDING-NOTES.md).

Started by Steam (`... %command%`), the script finds the game in Steam's command line and
puts itself just before it, so it runs inside the Steam Linux Runtime container with the
game.

BepInEx itself is not used: its MonoMod-based patching crashes on Besiege's Mono
(docs/NATIVE-PLAN.md, *Spike results*).

`windows/` holds the same release's Windows proxy, `winhttp.dll` (sha256
`0f39399eba05dea9419781187ae2a6b0555afcdf1859f1319b6213be7729013b`, from
`BepInEx_win_x64_5.4.23.6.zip`), and its `doorstop_config.ini` with
`target_assembly=BesiegeVR\BesiegeVR.Loader.dll`; both go into the game folder, which Windows
searches first for `winhttp.dll`. No launch script there.
