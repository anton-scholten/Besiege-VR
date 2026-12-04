#!/usr/bin/env bash
# Builds the spike (Loader.cs, VrSpike.cs, vrspike.cpp) and copies it into the game:
#   BesiegeVRSpike/{Loader,VrSpike,Mono.Cecil}.dll, run_besiegevr_spike.sh,
#   Besiege_Data/Plugins/x86_64/libvrspike.so (+ OpenXR loader).
# Uses UnityDoorstop and Mono.Cecil from BepInEx 5's Linux zip, unpacked in the game folder.
# Start: ./run_besiegevr_spike.sh ./Besiege.x86_64   Throwaway; see docs/NATIVE-PLAN.md.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$HERE/../.."
G="${BESIEGE_DIR:-/media/game_drive/SteamLibrary/steamapps/common/Besiege}"
B="${TMPDIR:-/tmp}/besiege-vr-build"
mkdir -p "$B"
[[ -x "$B/besiegecc" ]] || gcc -O1 -o "$B/besiegecc" "$REPO/tools/besiegecc.c" -ldl
export LIBMONO="$G/Besiege_Data/Mono/x86_64/libmono.so" MANAGED="$G/Besiege_Data/Managed" MONOETC="$G/Besiege_Data/Mono/etc"
D="$G/BesiegeVRSpike"
mkdir -p "$D"
cp "$G/BepInEx/core/Mono.Cecil.dll" "$D/"
"$B/besiegecc" -target:library -out:"$D/Loader.dll" -lib:"$MANAGED" -lib:"$D" \
    -r:UnityEngine.dll -r:Mono.Cecil.dll -r:System.dll "$HERE/Loader.cs"
"$B/besiegecc" -target:library -out:"$D/VrSpike.dll" -lib:"$MANAGED" -lib:"$D" \
    -r:UnityEngine.dll -r:Loader.dll -r:System.dll "$HERE/VrSpike.cs"
sed '0,/^target_assembly=/s|^target_assembly=.*|target_assembly="BesiegeVRSpike/Loader.dll"|' "$G/run_bepinex.sh" > "$G/run_besiegevr_spike.sh"
chmod +x "$G/run_besiegevr_spike.sh"
g++ -std=c++17 -O2 -shared -fPIC -o "$B/libvrspike.so" "$HERE/vrspike.cpp" \
    -static-libstdc++ -static-libgcc -Wl,-rpath,'$ORIGIN' -lGL -lX11 \
    -Wl,--no-as-needed -l:libjsoncpp.so.26 -l:libopenxr_loader.so.1 -Wl,--as-needed -lpthread
# Steam's soldier container has no libjsoncpp, which Debian's OpenXR loader needs: bundle it.
# libvrspike lists it before the loader, so it is loaded first from $ORIGIN and the loader's
# own need for it is met by the soname already loaded.
cp "$B/libvrspike.so" "$G/Besiege_Data/Plugins/x86_64/"
cp -L /usr/lib/x86_64-linux-gnu/libopenxr_loader.so.1 /usr/lib/x86_64-linux-gnu/libjsoncpp.so.26 "$G/Besiege_Data/Plugins/x86_64/"
echo "spike installed"
