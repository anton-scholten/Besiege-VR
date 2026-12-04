// Whether SteamVR is running, so the plugin only enters VR when it is, and where the
// plugin keeps its files.
#pragma once

#include <string>

namespace bvr {

// SteamVR's server process (vrserver) is running. Looking does not start it, which
// creating an OpenXR instance against SteamVR would.
bool steamVrRunning();

// A file in the settings folder (~/.config/besiege-vr, or under $XDG_CONFIG_HOME), made if missing.
std::string configFile(const std::string& name);

}  // namespace bvr
