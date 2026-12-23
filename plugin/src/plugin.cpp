// Besiege VR's native plugin: the OpenXR half, inside the game (docs/NATIVE-PLAN.md, step 3).
//
// Unity loads libbesiegevr.so from Besiege_Data/Plugins/x86_64; the mod (VrNative.cs) calls
// in by P/Invoke. A thread of ours enters VR whenever SteamVR runs (or the runtime named by
// BESIEGEVR_RUNTIME / XR_RUNTIME_JSON is there) and runs the frame loop that was the separate helper program.
// What crossed the process boundary before goes through function calls now:
//   pose and layout   bvr_request("/frame?...") answers what GET /frame answered
//   the eyes          GL.IssuePluginEvent after the compositor, with the pose id they used
//   the menus         read back from the same frame on the GPU (backend_unity_gl.cpp)
#include "backend_unity_gl.h"
#include "export.h"
#include "link.h"
#include "steamvr.h"
#include "xr_core.h"
#ifdef _WIN32
#include "input_win.h"
#include <windows.h>
#else
#include "input_x11.h"
#include "x11_errors.h"
#include <sys/utsname.h>
#include <unistd.h>
#endif

#include <atomic>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <ctime>
#include <fcntl.h>
#ifdef _WIN32
#include <io.h>
#endif
#include <mutex>
#include <string>
#include <thread>
#include <vector>

using namespace bvr;

namespace {

std::atomic<bool> g_quit{false};
std::thread* g_thread = nullptr;  // never destroyed: the process may end with it running
std::mutex g_startMutex;

// The link the mod talks to. Never destroyed, like the thread.
Link& sharedLink() {
    static Link* h = new Link;
    return *h;
}

std::string envOr(const char* name, const char* fallback) {
    const char* v = getenv(name);
    return v && *v ? v : fallback;
}

#ifdef _WIN32
typedef WinInput PlatformInput;
void setEnv(const char* name, const char* value) { _putenv_s(name, value); }
void markXThreadOurs() {}
void installXErrorHandler() {}

// Wine and Proton run Windows programs on Linux: there SteamVR's vrserver is a Linux process,
// not in Wine's process list, and OpenXR goes to it through Proton's wineopenxr.
bool underWine() {
    HMODULE ntdll = GetModuleHandleA("ntdll.dll");
    return ntdll && GetProcAddress(ntdll, "wine_get_version") != nullptr;
}

// For a player's report: which Windows, which Wine, which OpenXR runtime the loader will take.
void logSystem() {
    typedef LONG(WINAPI * RtlGetVersionFn)(OSVERSIONINFOW*);
    HMODULE ntdll = GetModuleHandleA("ntdll.dll");
    RtlGetVersionFn getVersion = ntdll ? (RtlGetVersionFn)(void*)GetProcAddress(ntdll, "RtlGetVersion") : nullptr;
    OSVERSIONINFOW v = {};
    v.dwOSVersionInfoSize = sizeof v;
    if (getVersion && getVersion(&v) == 0)
        fprintf(stderr, "[vr] Windows %lu.%lu build %lu\n", v.dwMajorVersion, v.dwMinorVersion, v.dwBuildNumber);
    typedef const char*(__cdecl * WineVersionFn)();
    WineVersionFn wine = ntdll ? (WineVersionFn)(void*)GetProcAddress(ntdll, "wine_get_version") : nullptr;
    if (wine) fprintf(stderr, "[vr] Wine %s\n", wine());
    char runtime[1024] = {};
    DWORD size = sizeof runtime;
    if (RegGetValueA(HKEY_LOCAL_MACHINE, "SOFTWARE\\Khronos\\OpenXR\\1", "ActiveRuntime", RRF_RT_REG_SZ, nullptr,
                     runtime, &size) == ERROR_SUCCESS)
        fprintf(stderr, "[vr] active OpenXR runtime: %s\n", runtime);
    else
        fprintf(stderr, "[vr] no active OpenXR runtime in the registry (SteamVR settings -> OpenXR)\n");
}
#else
typedef X11Input PlatformInput;
void setEnv(const char* name, const char* value) { setenv(name, value, 1); }
bool underWine() { return false; }

std::string firstLineWith(const char* path, const char* key) {
    FILE* f = fopen(path, "r");
    if (!f) return "";
    char line[512];
    std::string found;
    const size_t n = strlen(key);
    while (fgets(line, sizeof line, f))
        if (strncmp(line, key, n) == 0) {
            found = line + n;
            while (!found.empty() && (found.back() == '\n' || found.back() == '"')) found.pop_back();
            if (!found.empty() && found[0] == '"') found.erase(0, 1);
            break;
        }
    fclose(f);
    return found;
}

std::string linkTarget(const std::string& path) {
    char buf[1024];
    const ssize_t n = readlink(path.c_str(), buf, sizeof buf - 1);
    if (n <= 0) return access(path.c_str(), R_OK) == 0 ? path : "";
    buf[n] = 0;
    return path + " -> " + buf;
}

// For a player's report: the distribution (the host's, from inside Steam's container), the
// kernel, the session type, and the OpenXR runtime files the loader would take.
void logSystem() {
    std::string os = firstLineWith("/run/host/os-release", "PRETTY_NAME=");
    if (os.empty()) os = firstLineWith("/etc/os-release", "PRETTY_NAME=");
    struct utsname u = {};
    uname(&u);
    fprintf(stderr, "[vr] %s, kernel %s %s, session %s\n", os.empty() ? "unknown distribution" : os.c_str(), u.release,
            u.machine, envOr("XDG_SESSION_TYPE", "?").c_str());
    const std::string home = envOr("HOME", "");
    const std::string config = envOr("XDG_CONFIG_HOME", (home + "/.config").c_str());
    const std::string candidates[] = {config + "/openxr/1/active_runtime.json", "/etc/xdg/openxr/1/active_runtime.json",
                                      "/run/host/etc/xdg/openxr/1/active_runtime.json"};
    bool any = false;
    for (const std::string& c : candidates) {
        const std::string t = linkTarget(c);
        if (t.empty()) continue;
        fprintf(stderr, "[vr] OpenXR active runtime file: %s\n", t.c_str());
        any = true;
    }
    if (!any) fprintf(stderr, "[vr] no OpenXR active_runtime.json (SteamVR is found on its own)\n");
}
#endif

bool fileExists(const std::string& path) {
    FILE* f = fopen(path.c_str(), "rb");
    if (f) fclose(f);
    return f != nullptr;
}

// The SteamVR folders Steam keeps its library in, most likely first. A second library
// is listed in libraryfolders.vdf; reading its "path" lines is enough.
std::string findSteamVrRuntime() {
    std::string home = envOr("HOME", "");
    std::vector<std::string> steams = {home + "/.local/share/Steam", home + "/.steam/steam",
                                       home + "/.var/app/com.valvesoftware.Steam/.local/share/Steam"};
    std::vector<std::string> libraries;
    for (const std::string& steam : steams) {
        libraries.push_back(steam);
        FILE* f = fopen((steam + "/steamapps/libraryfolders.vdf").c_str(), "rb");
        if (!f) continue;
        char line[1024];
        while (fgets(line, sizeof line, f)) {
            const char* key = strstr(line, "\"path\"");
            if (!key) continue;
            const char* open = strchr(key + 6, '"');
            const char* close = open ? strchr(open + 1, '"') : nullptr;
            if (!close) continue;
            libraries.push_back(std::string(open + 1, close));
        }
        fclose(f);
    }
    for (const std::string& lib : libraries) {
        std::string candidate = lib + "/steamapps/common/SteamVR/steamxr_linux64.json";
        if (fileExists(candidate)) return candidate;
    }
    return "";
}

// Which OpenXR runtime the loader picks: steamvr, monado, or a manifest path. The loader
// reads XR_RUNTIME_JSON, so setting it before the instance is made is all it takes.
bool selectRuntime(const std::string& which) {
    std::string manifest = which;
#ifdef _WIN32
    // Windows' OpenXR loader takes the active runtime from the registry (SteamVR's own setting,
    // "Set SteamVR as OpenXR runtime"); Monado is a Linux runtime.
    if (which == "steamvr" || which == "monado") {
        fprintf(stderr, "[vr] OpenXR runtime: the system's active one\n");
        return true;
    }
#endif
    if (which == "steamvr") {
        manifest = findSteamVrRuntime();
        if (manifest.empty()) {
            fprintf(stderr, "[vr] SteamVR not found in any Steam library\n");
            return false;
        }
    } else if (which == "monado") {
        const std::string home = envOr("HOME", "");
        const std::string candidates[] = {home + "/.local/share/besiege-vr-xr/prefix/share/openxr/1/openxr_monado.json",
                                          "/usr/local/share/openxr/1/openxr_monado.json",
                                          "/usr/share/openxr/1/openxr_monado.json"};
        manifest.clear();
        for (const std::string& c : candidates)
            if (fileExists(c)) {
                manifest = c;
                break;
            }
        if (manifest.empty()) {
            fprintf(stderr, "[vr] no openxr_monado.json found\n");
            return false;
        }
    } else if (!fileExists(manifest)) {
        fprintf(stderr, "[vr] runtime manifest %s does not exist\n", manifest.c_str());
        return false;
    }
    setEnv("XR_RUNTIME_JSON", manifest.c_str());
    fprintf(stderr, "[vr] OpenXR runtime manifest: %s\n", manifest.c_str());
    return true;
}

// BESIEGEVR_OPTIONS: space-separated switches for testing and measuring, what the separate
// helper took on its command line. Unknown ones are reported and ignored.
void readOptions(XrOptions& o) {
    const std::string all = envOr("BESIEGEVR_OPTIONS", "");
    size_t pos = 0;
    while (pos < all.size()) {
        size_t end = all.find(' ', pos);
        if (end == std::string::npos) end = all.size();
        const std::string w = all.substr(pos, end - pos);
        pos = end + 1;
        if (w.empty()) continue;
        if (w == "projection-eyes") o.eyeQuads = false;
        else if (w == "eyes-at-focus") o.eyeQuadsAtFocus = true;
        else if (w == "no-menus") o.menus = false;
        else if (w == "no-controllers") o.controllers = false;
        else if (w == "no-runtime-models") o.runtimeModels = false;
        else if (w == "runtime-models") o.runtimeModels = true;
        else if (w == "test-pointer") o.testPointer = true;
        else if (w == "test-sway") o.testSway = true;
        else if (w.compare(0, 9, "eye-size=") == 0) {
            if (sscanf(w.c_str() + 9, "%dx%d", &o.eyeWidth, &o.eyeHeight) != 2) o.eyeWidth = o.eyeHeight = 0;
        }
        else if (w.compare(0, 11, "latency-ms=") == 0) o.latencyMs = atoi(w.c_str() + 11);
        else {
            fprintf(stderr, "[vr] BESIEGEVR_OPTIONS: unknown %s\n", w.c_str());
            continue;
        }
        fprintf(stderr, "[vr] option %s\n", w.c_str());
    }
}

void sleepUnlessQuit(int ms) {
    for (int t = 0; t < ms && !g_quit; t += 100) std::this_thread::sleep_for(std::chrono::milliseconds(100));
}

// One headset session: a fresh backend, input and OpenXR instance, torn down when the
// runtime goes. The link then answers 503, so the mod switches VR off.
void runOnce(const XrOptions& options) {
    UnityGlBackend backend(&g_quit);
    PlatformInput input;
    XrHelper xr(backend, &input);
    if (xr.init(options, &g_quit)) xr.run(sharedLink(), g_quit);
    sharedLink().clear();  // also drops the model source, which points into `xr`
}

// VR whenever the runtime is there, the game flat otherwise. Without a runtime named, that
// means while SteamVR runs: creating an OpenXR instance against SteamVR starts it, so this
// only does that once SteamVR is up; and once the player has left (quit the app from the
// dashboard, or SteamVR failed it), not again until SteamVR restarts. A server is trusted once
// it has run 5 s: SteamVR stops and starts vrserver in quick succession (a server that finds no
// headset quits at once), and an instance made against one on its way out failed and had
// SteamVR's client start yet another from inside the game, which crashed as it quit.
void vrThread() {
    markXThreadOurs();
    XrOptions options;
    options.verbose = true;
    readOptions(options);
    const std::string named = envOr("BESIEGEVR_RUNTIME", "");
    const bool wine = underWine();
    if (wine)
        fprintf(stderr, "[vr] running under Wine: VR whenever the runtime has a headset; Proton's OpenXR opens no "
                        "OpenGL session (use the Linux build there)\n");
    const bool explicitRuntime = !named.empty() || getenv("XR_RUNTIME_JSON") != nullptr || wine;
    if (!named.empty() && !selectRuntime(named)) return;

    int usedPid = 0;   // the server the last session ran against
    int seenPid = 0;   // the server seen now, and since when
    auto seenSince = std::chrono::steady_clock::now();
    int said = 0;  // which wait was last reported: 1 for SteamVR to start, 2 for it to restart
    while (!g_quit) {
        if (!explicitRuntime) {
            const int pid = steamVrServerPid();
            if (pid != seenPid) {
                seenPid = pid;
                seenSince = std::chrono::steady_clock::now();
            }
            const bool up = pid != 0;
            const bool settled = up && std::chrono::steady_clock::now() - seenSince >= std::chrono::seconds(5);
            if (!settled || pid == usedPid) {
                int now = up && pid == usedPid ? 2 : 1;
                if (said != now)
                    fprintf(stderr, now == 2 ? "[vr] out of VR until SteamVR restarts\n"
                                             : "[vr] waiting for SteamVR; the game plays flat until it starts\n");
                said = now;
                sleepUnlessQuit(1000);
                continue;
            }
            fprintf(stderr, "[vr] SteamVR is running (vrserver %d)\n", pid);
            usedPid = pid;
            if (!selectRuntime("steamvr")) continue;
        }
        said = 0;
        runOnce(options);
        if (g_quit) break;
        if (explicitRuntime) {
            fprintf(stderr, "[vr] no headset session; trying again in 5 s\n");
            sleepUnlessQuit(5000);
        }
    }
    fprintf(stderr, "[vr] stopped\n");
}

void onRenderEvent(int eventId) { unitygl::onRenderEvent(eventId); }

// The last answer of bvr_request, for bvr_response. Only the game's main thread asks.
std::vector<uint8_t> g_answer;

}  // namespace

extern "C" {

// Unity calls these on loading and unloading the plugin. Its graphics interface is not asked
// for: GetInterface with IUnityGraphics' GUID crashed Unity 5.4. The GL context is read on
// the render thread instead.
BVR_EXPORT void UnityPluginLoad(void*) {}
BVR_EXPORT void UnityPluginUnload() {}

// Starts the VR thread, once. `logPath`: our messages (and anything else written to the
// process's stderr) go there.
BVR_EXPORT int bvr_start(const char* logPath) {
    std::lock_guard<std::mutex> lock(g_startMutex);
    if (g_thread) return 1;
#ifdef _WIN32
    if (logPath && *logPath && freopen(logPath, "w", stderr)) setvbuf(stderr, nullptr, _IONBF, 0);
#else
    if (logPath && *logPath) {
        int fd = open(logPath, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0644);
        if (fd >= 0) {
            dup2(fd, 2);
            close(fd);
            setvbuf(stderr, nullptr, _IONBF, 0);
        }
    }
#endif
    char stamp[32];
    time_t now = time(nullptr);
    strftime(stamp, sizeof stamp, "%Y-%m-%d %H:%M:%S", localtime(&now));
    fprintf(stderr, "[vr] Besiege VR native plugin, %s\n", stamp);
    logSystem();
    installXErrorHandler();
    if (!getenv("BESIEGEVR_KEEP_ENV")) scrubLaunchEnvironment();
    g_quit = false;
    g_thread = new std::thread(vrThread);
    return 1;
}

// Ends the headset session (the runtime is asked to, as SteamVR wants) and the thread.
BVR_EXPORT void bvr_shutdown() {
    std::lock_guard<std::mutex> lock(g_startMutex);
    if (!g_thread) return;
    g_quit = true;
    if (g_thread->joinable()) g_thread->join();
    fprintf(stderr, "[vr] shut down\n");
}

BVR_EXPORT void* bvr_render_event_func() { return (void*)&onRenderEvent; }

BVR_EXPORT int bvr_have_context() { return unitygl::haveContext() ? 1 : 0; }

// After the compositor drew: returns the render event to issue for this frame.
// `eyeWidth`, `eyeHeight`: each eye's own texture, handed over by the two events after the
// returned one (the mod makes it the render target first); 0: the eyes are in the window.
BVR_EXPORT int bvr_eyes_drawn(uint32_t poseId, int width, int height, int eyeWidth,
                                                          int eyeHeight) {
    return unitygl::queueFrame(poseId, width, height, eyeWidth, eyeHeight, sharedLink().layout());
}

// Vibrates a controller (0 left, 1 right): amplitude 0-1, `hz` 0 for the runtime's own frequency,
// `delay` seconds from now. Played by the frame loop, scaled by the strength in the request (hv=).
BVR_EXPORT void bvr_haptic(int hand, float amplitude, float seconds, float hz, float delay) {
    HapticPulse p;
    p.hand = hand;
    p.amplitude = amplitude;
    p.seconds = seconds;
    p.hz = hz;
    p.delay = delay;
    sharedLink().addPulse(p);
}

// One request of the protocol (docs/PROTOCOL.md) without the socket: returns the status
// (200, 503, 404) and the answer's length; bvr_response copies the answer out.
BVR_EXPORT int bvr_request(const char* target, int* length) {
    int status = sharedLink().handle(target ? target : "/", g_answer);
    if (length) *length = int(g_answer.size());
    return status;
}

BVR_EXPORT int bvr_response(uint8_t* buffer, int capacity) {
    int n = int(g_answer.size()) < capacity ? int(g_answer.size()) : capacity;
    if (n > 0) memcpy(buffer, g_answer.data(), size_t(n));
    return n;
}

}  // extern "C"
