// Starting the game from the helper, so one Steam launch option brings up both:
//   besiege-vr-helper [options] %command%
// and telling whether SteamVR is running, so the helper only enters VR when it is.
#pragma once

#include <string>
#include <vector>

namespace bvr {

// SteamVR's server process is running (vrserver / vrserver.exe). Looking does not start it,
// which creating an OpenXR instance against SteamVR would.
bool steamVrRunning();

// A file in the helper's own settings folder (~/.config/besiege-vr, %APPDATA%\besiege-vr),
// made if missing.
std::string configFile(const std::string& name);

class GameProcess {
public:
    ~GameProcess();

    // argv[first..argc) is the game's command line, as Steam's %command% expands it.
    // Linux: call before any thread is started (it forks).
    bool start(int argc, char** argv, int first);
    bool running();          // false once the game has exited
    int exitCode() const { return exitCode_; }
    void terminate();        // passes a stop request on to the game

private:
    int exitCode_ = 0;
    bool running_ = false;
#ifdef _WIN32
    void* process_ = nullptr;
#else
    int pid_ = -1;
#endif
};

}  // namespace bvr
