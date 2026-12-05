// Whether SteamVR is running, so the plugin only enters VR when it is, and where the
// plugin keeps its files.
#pragma once

#include <string>

namespace bvr {

// SteamVR's server process (vrserver) is running. Looking does not start it, which
// creating an OpenXR instance against SteamVR would.
bool steamVrRunning();

// The pid of SteamVR's server, 0 when none runs.
int steamVrServerPid();

// Takes out of the game's environment what the launch script put there for the game alone:
// libdoorstop.so in LD_PRELOAD, the DOORSTOP_* variables, the malloc tunables and the game
// folder in LD_LIBRARY_PATH. glibc and doorstop read them once, at the game's start, so the
// game keeps them; what the game starts (SteamVR's OpenXR client starts vrserver, vrmonitor,
// vrcompositor and vrwebhelper when it finds none running) would otherwise inherit them.
void scrubLaunchEnvironment();

// A file in the settings folder (~/.config/besiege-vr, or under $XDG_CONFIG_HOME), made if missing.
std::string configFile(const std::string& name);

}  // namespace bvr
