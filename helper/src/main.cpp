// Besiege VR helper: the half of Besiege VR that talks to the headset.
// The mod renders both eyes into the game window; this captures them and hands
// them to the OpenXR runtime, and serves the mod the head pose. docs/PROTOCOL.md.

#include "http_server.h"
#include "launch.h"
#include "xr_core.h"

#ifdef _WIN32
#include "backend_d3d11_win.h"
#include "input_win.h"
#else
#include "backend_gl_x11.h"
#include "capture_x11.h"
#include "input_x11.h"
#include "stamp.h"
#include "x11_errors.h"

#include <X11/Xlib.h>
#endif

#include <atomic>
#include <chrono>
#include <cmath>
#include <csignal>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <ctime>
#include <string>
#include <thread>
#include <vector>

using namespace bvr;

namespace {

std::atomic<bool> g_quit{false};

void onSignal(int) { g_quit = true; }

bool fileExists(const std::string& path) {
    FILE* f = fopen(path.c_str(), "rb");
    if (f) fclose(f);
    return f != nullptr;
}

std::string envOr(const char* name, const char* fallback) {
    const char* v = getenv(name);
    return v && *v ? v : fallback;
}

// The SteamVR folders Steam keeps its library in, most likely first. A second library
// is listed in libraryfolders.vdf; reading its "path" lines is enough.
std::string findSteamVrRuntime() {
#ifdef _WIN32
    const char* manifest = "steamxr_win64.json";
    std::vector<std::string> steams = {envOr("ProgramFiles(x86)", "C:\\Program Files (x86)") + "\\Steam"};
    const char sep = '\\';
#else
    const char* manifest = "steamxr_linux64.json";
    std::string home = envOr("HOME", "");
    std::vector<std::string> steams = {home + "/.local/share/Steam", home + "/.steam/steam",
                                       home + "/.var/app/com.valvesoftware.Steam/.local/share/Steam"};
    const char sep = '/';
#endif
    std::vector<std::string> libraries;
    for (const std::string& steam : steams) {
        libraries.push_back(steam);
        FILE* f = fopen((steam + sep + "steamapps" + sep + "libraryfolders.vdf").c_str(), "rb");
        if (!f) continue;
        char line[1024];
        while (fgets(line, sizeof line, f)) {
            const char* key = strstr(line, "\"path\"");
            if (!key) continue;
            const char* open = strchr(key + 6, '"');
            const char* close = open ? strchr(open + 1, '"') : nullptr;
            if (!close) continue;
            std::string path;
            for (const char* c = open + 1; c < close; c++) {
                if (*c == '\\' && c[1] == '\\') c++;  // vdf escapes backslashes
                path += *c;
            }
            libraries.push_back(path);
        }
        fclose(f);
    }
    for (const std::string& lib : libraries) {
        std::string candidate = lib + sep + "steamapps" + sep + "common" + sep + "SteamVR" + sep + manifest;
        if (fileExists(candidate)) return candidate;
    }
    return "";
}

// --runtime: which OpenXR runtime the loader picks, instead of the system's active one.
// The loader reads XR_RUNTIME_JSON, so setting it before the instance is made is all it takes.
bool selectRuntime(const std::string& which) {
    std::string manifest = which;
    if (which == "steamvr") {
        manifest = findSteamVrRuntime();
        if (manifest.empty()) {
            fprintf(stderr, "[helper] --runtime steamvr: SteamVR not found in any Steam library\n");
            return false;
        }
    } else if (which == "monado") {
#ifdef _WIN32
        fprintf(stderr, "[helper] --runtime monado: give the path of Monado's manifest (.json) instead\n");
        return false;
#else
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
            fprintf(stderr, "[helper] --runtime monado: no openxr_monado.json found\n");
            return false;
        }
#endif
    } else if (!fileExists(manifest)) {
        fprintf(stderr, "[helper] --runtime: %s does not exist\n", manifest.c_str());
        return false;
    }
#ifdef _WIN32
    _putenv_s("XR_RUNTIME_JSON", manifest.c_str());
#else
    setenv("XR_RUNTIME_JSON", manifest.c_str(), 1);
#endif
    fprintf(stderr, "[helper] OpenXR runtime manifest: %s\n", manifest.c_str());
    return true;
}

void usage() {
    fprintf(stderr,
            "usage: besiege-vr-helper [options]\n"
            "       besiege-vr-helper [options] GAME [ARGS...]   (Steam launch option: <helper> %%command%%)\n"
            "\n"
            "With a game command the helper starts the game, enters VR whenever SteamVR is running,\n"
            "leaves it when SteamVR closes, and exits with the game. It logs to helper.log in its\n"
            "settings folder unless --log says otherwise.\n"
            "\n"
            "  --port N            port the mod polls (default 47811)\n"
            "  --window NAME       game window title or class to capture (default besiege)\n"
            "  --latency-ms N      predict the game's pose N ms ahead (default: one display period;\n"
            "                      -2: as far as the eyes are measured to take to reach the headset)\n"
            "  --panel-distance M  UI panel distance, metres (default 1.1)\n"
            "  --panel-drop M      UI panel height below eye level, metres (default 0.35)\n"
            "  --panel-width M     UI panel width, metres (default 1.0)\n"
            "  --panel-tilt DEG    UI panel tilt (default 20)\n"
            "  --runtime R         OpenXR runtime: steamvr, monado, or a manifest .json path\n"
            "                      (default: SteamVR if it is running, else the system's active runtime;\n"
            "                      with a game command, given a runtime the helper does not wait for SteamVR)\n"
            "  --log FILE          write messages to FILE instead of the terminal\n"
            "  --no-runtime-models don't ask the runtime for its controller models; draw simple ones\n"
            "  --no-controllers    don't let tracked controllers move the mouse or press keys\n"
            "  --test-pointer      no controllers: point into the world where you look (testing)\n"
            "  --no-menus          capture the eyes only (measuring)\n"
            "  --projection-eyes   submit the eyes as a projection layer, not as two far quads\n"
            "                      (only for runtimes that reproject projection layers)\n"
            "  --eyes-at-focus     place the eye quads at the depth the mod reports, not far away\n"
            "  --verbose           print timing every 5 seconds\n"
#ifndef _WIN32
            "  --no-xr             no headset: serve a synthetic swaying head, check the game's\n"
            "                      stamps, and with --snapshot FILE save one captured frame (PPM)\n"
#endif
    );
}

#ifndef _WIN32
// Without a runtime: a head swaying left and right, IPD 64 mm, 90 degree field of view.
void runSynthetic(HttpServer& http, const std::string& match, const char* snapshot) {
    using Clock = std::chrono::steady_clock;
    X11Capture capture;
    if (!capture.open()) return;
    const auto start = Clock::now();
    auto lastAttach = start - std::chrono::seconds(10), lastReport = start;
    uint32_t id = 0, lastStamp = 0;
    int stamps = 0, frames = 0;
    double age = 0;
    bool saved = snapshot == nullptr;

    while (!g_quit) {
        double t = std::chrono::duration<double>(Clock::now() - start).count();
        float yaw = float(25.0 * M_PI / 180.0 * std::sin(0.5 * t));
        PoseRecord record;
        record.id = ++id;
        for (int e = 0; e < 2; e++) {
            float x = e == 0 ? -0.032f : 0.032f;
            EyeView& v = record.eye[e];
            v.pos[0] = x * std::cos(yaw);
            v.pos[1] = 0;
            v.pos[2] = -x * std::sin(yaw);
            v.ori[0] = 0, v.ori[1] = std::sin(yaw / 2), v.ori[2] = 0, v.ori[3] = std::cos(yaw / 2);
        }
        http.publish(record, true, 1440, 1440, 90);
        frames++;

        if (std::chrono::duration<double>(Clock::now() - lastAttach).count() > 1.0) {
            capture.attach(match);
            lastAttach = Clock::now();
        }
        Layout layout = http.layout();
        int stride = 0;
        uint32_t stamp = 0;
        if (layout.valid() && capture.attached()) {
            Rect r = layout.stamp();
            const uint8_t* px = capture.grab(0, r, stride);
            if (px && decodeStamp(px, r.w, r.h, stride, r.x, r.y, layout, stamp) && stamp != lastStamp) {
                lastStamp = stamp;
                stamps++;
                age += double(id - stamp);
                if (!saved && t > 3.0) {
                    Rect all = unite(unite(unite(layout.left, layout.right), r), layout.panel);
                    const uint8_t* img = capture.grab(3, all, stride);
                    FILE* f = img ? fopen(snapshot, "wb") : nullptr;
                    if (f) {
                        fprintf(f, "P6\n%d %d\n255\n", all.w, all.h);
                        for (int y = 0; y < all.h; y++)
                            for (int x = 0; x < all.w; x++) {
                                const uint8_t* p = img + y * stride + x * 4;
                                fputc(p[2], f), fputc(p[1], f), fputc(p[0], f);
                            }
                        fclose(f);
                        fprintf(stderr, "[helper] saved %s (%dx%d)\n", snapshot, all.w, all.h);
                    }
                    saved = true;
                }
            }
        }

        double since = std::chrono::duration<double>(Clock::now() - lastReport).count();
        if (since >= 5) {
            fprintf(stderr, "[helper] synthetic: %.0f poses/s, %.0f requests total, %.0f stamped game frames/s, pose age %.1f frames%s\n",
                    frames / since, double(http.requestCount()), stamps / since, stamps ? age / stamps : 0.0,
                    capture.attached() ? "" : ", game window not found");
            frames = stamps = 0;
            age = 0;
            lastReport = Clock::now();
        }
        std::this_thread::sleep_for(std::chrono::microseconds(11111));
    }
}
#endif

#ifdef _WIN32
using PlatformBackend = D3D11Backend;
using PlatformInput = WinInput;
#else
using PlatformBackend = GlX11Backend;
using PlatformInput = X11Input;
#endif

// Sleeps in short steps, so a quit request is not kept waiting.
void sleepUnlessQuit(int ms) {
    for (int t = 0; t < ms && !g_quit; t += 100) std::this_thread::sleep_for(std::chrono::milliseconds(100));
}

// One headset session: a fresh backend, input and OpenXR instance, torn down when the
// runtime goes. The mod is told the headset is gone, so it switches VR off.
void runOnce(HttpServer& http, const XrOptions& options) {
    PlatformBackend backend;
    PlatformInput input;
    XrHelper xr(backend, &input);
    if (xr.init(options, &g_quit)) xr.run(http, g_quit);
    http.clear();  // also drops the model source, which points into `xr`
}

// Beside a game the helper started: VR whenever the runtime is there, the game flat otherwise.
// Without --runtime that means while SteamVR runs. Creating an OpenXR instance against SteamVR
// starts it, so the helper only does that once SteamVR is up; and once the player has left
// (quit the app from the dashboard, or SteamVR failed it), not again until SteamVR restarts.
void runBesideGame(HttpServer& http, const XrOptions& options, bool explicitRuntime) {
    bool armed = true;
    int said = 0;  // which wait was last reported: 1 for SteamVR to start, 2 for it to restart
    while (!g_quit) {
        if (!explicitRuntime) {
            bool up = steamVrRunning();
            if (!up) armed = true;
            if (!up || !armed) {
                int now = up ? 2 : 1;
                if (said != now)
                    fprintf(stderr, up ? "[helper] out of VR until SteamVR restarts\n"
                                       : "[helper] waiting for SteamVR; the game plays flat until it starts\n");
                said = now;
                sleepUnlessQuit(1000);
                continue;
            }
            fprintf(stderr, "[helper] SteamVR is running\n");
            armed = false;
            if (!selectRuntime("steamvr")) continue;
        }
        said = 0;
        runOnce(http, options);
        if (g_quit) break;
        if (explicitRuntime) {
            fprintf(stderr, "[helper] no headset session; trying again in 5 s\n");
            sleepUnlessQuit(5000);
        }
    }
}

// The game died: Unity overwrites its log on the next start, so keep a copy beside ours.
// Linux only for now (Unity 5.4 on Windows writes output_log.txt beside the game instead).
void keepGameLog() {
#ifndef _WIN32
    std::string from = envOr("HOME", "") + "/.config/unity3d/Spiderling Games/Besiege/Player.log";
    char stamp[32];
    time_t now = time(nullptr);
    strftime(stamp, sizeof stamp, "%Y%m%d-%H%M%S", localtime(&now));
    std::string to = configFile(std::string("crash-") + stamp + ".log");
    FILE* in = fopen(from.c_str(), "rb");
    if (!in) return;
    FILE* out = fopen(to.c_str(), "wb");
    if (out) {
        char buf[65536];
        size_t n;
        while ((n = fread(buf, 1, sizeof buf, in)) > 0) fwrite(buf, 1, n, out);
        fclose(out);
        fprintf(stderr, "[helper] kept the game's log: %s\n", to.c_str());
    }
    fclose(in);
#endif
}

}  // namespace

int main(int argc, char** argv) {
#ifndef _WIN32
    XInitThreads();          // the capture thread and the frame loop each use Xlib
    installXErrorHandler();  // a vanished game window must not end the helper
#endif
    XrOptions options;
    int port = 47811;
    bool synthetic = false;
    const char* snapshot = nullptr;
    std::string runtime;
    std::string logPath;
    int gameArg = -1;  // where the game's command line starts, if there is one

    for (int i = 1; i < argc; i++) {
        std::string a = argv[i];
        bool hasValue = i + 1 < argc;
        if (a == "--") {
            gameArg = i + 1;
            break;
        }
        if (a.empty() || a[0] != '-') {
            gameArg = i;
            break;
        }
        if (a == "--port" && hasValue) port = atoi(argv[++i]);
        else if (a == "--window" && hasValue) options.windowMatch = argv[++i];
        else if (a == "--latency-ms" && hasValue) options.latencyMs = atoi(argv[++i]);
        else if (a == "--panel-distance" && hasValue) options.panelDistance = float(atof(argv[++i]));
        else if (a == "--panel-drop" && hasValue) options.panelDrop = float(atof(argv[++i]));
        else if (a == "--panel-width" && hasValue) options.panelWidth = float(atof(argv[++i]));
        else if (a == "--panel-tilt" && hasValue) options.panelTilt = float(atof(argv[++i]));
        else if (a == "--snapshot" && hasValue) snapshot = argv[++i];
        else if (a == "--runtime" && hasValue) runtime = argv[++i];
        else if (a == "--log" && hasValue) logPath = argv[++i];
        else if (a == "--verbose") options.verbose = true;
        else if (a == "--no-controllers") options.controllers = false;
        else if (a == "--test-pointer") options.testPointer = true;
        else if (a == "--no-menus") options.menus = false;
        else if (a == "--no-runtime-models") options.runtimeModels = false;
        else if (a == "--projection-eyes") options.eyeQuads = false;
        else if (a == "--eyes-at-focus") options.eyeQuadsAtFocus = true;
        else if (a == "--no-xr") synthetic = true;
        else {
            usage();
            return a == "--help" || a == "-h" ? 0 : 2;
        }
    }
    const bool withGame = gameArg >= 0;
    if (withGame && (gameArg >= argc || synthetic)) {
        usage();
        return 2;
    }

    // Started by Steam nobody sees the terminal, so the messages go to a file, with the
    // frame timing every 5 seconds: what to look at when the headset stutters.
    if (withGame && logPath.empty()) logPath = configFile("helper.log");
    if (withGame) options.verbose = true;
    if (!logPath.empty()) {
        if (!freopen(logPath.c_str(), "w", stderr)) return 1;
        setvbuf(stderr, nullptr, _IONBF, 0);
    }

    // The game first, before any thread exists (Linux forks), and whatever happens to VR
    // after this, the game runs.
    GameProcess game;
    if (withGame) {
        if (!game.start(argc, argv, gameArg)) return 127;
        fprintf(stderr, "[helper] started the game: %s\n", argv[gameArg]);
    }

    signal(SIGINT, onSignal);
    signal(SIGTERM, onSignal);

    // Without --runtime and with no XR_RUNTIME_JSON of the player's own, a running SteamVR is
    // what they mean: the system's active runtime may well be another (Monado).
    const bool explicitRuntime = !runtime.empty() || getenv("XR_RUNTIME_JSON") != nullptr;
    bool vr = synthetic || runtime.empty() || selectRuntime(runtime);

    HttpServer http;
    vr = vr && http.start(port);
    if (vr) fprintf(stderr, "[helper] listening on 127.0.0.1:%d; start Besiege with the Besiege VR mod enabled\n", port);

    if (!withGame) {
        if (!vr) return runtime.empty() ? 1 : 2;
#ifndef _WIN32
        if (synthetic) {
            runSynthetic(http, options.windowMatch, snapshot);
            return 0;
        }
#else
        (void)synthetic;
        (void)snapshot;
#endif
        if (!explicitRuntime && steamVrRunning()) {
            fprintf(stderr, "[helper] SteamVR is running\n");
            selectRuntime("steamvr");
        }
        PlatformBackend backend;
        PlatformInput input;
        XrHelper xr(backend, &input);
        if (!xr.init(options)) return 1;
        xr.run(http, g_quit);
        return 0;
    }

    // The game's lifetime is the helper's: when it exits, so does the helper.
    std::atomic<bool> gameGone{false};
    std::thread watcher([&] {
        while (!g_quit) {
            if (!game.running()) {
                gameGone = true;
                g_quit = true;
                break;
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(250));
        }
    });
    if (vr) runBesideGame(http, options, explicitRuntime);
    else fprintf(stderr, "[helper] no VR this time; waiting for the game to exit\n");
    watcher.join();  // only after g_quit: the game exited, or the helper was asked to stop
    if (!gameGone) {
        fprintf(stderr, "[helper] stopping the game\n");
        game.terminate();
    }
    while (game.running()) std::this_thread::sleep_for(std::chrono::milliseconds(100));
    fprintf(stderr, "[helper] the game exited (%d)\n", game.exitCode());
    if (game.exitCode() != 0 && gameGone) keepGameLog();
    return game.exitCode();
}
