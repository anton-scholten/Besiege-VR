// Besiege VR helper: the half of Besiege VR that talks to the headset.
// The mod renders both eyes into the game window; this captures them and hands
// them to the OpenXR runtime, and serves the mod the head pose. docs/PROTOCOL.md.

#include "http_server.h"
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
#include <string>
#include <thread>

using namespace bvr;

namespace {

std::atomic<bool> g_quit{false};

void onSignal(int) { g_quit = true; }

void usage() {
    fprintf(stderr,
            "usage: besiege-vr-helper [options]\n"
            "  --port N            port the mod polls (default 47811)\n"
            "  --window NAME       game window title or class to capture (default besiege)\n"
            "  --latency-ms N      extra pose prediction for the game (default: one display period)\n"
            "  --panel-distance M  UI panel distance, metres (default 1.1)\n"
            "  --panel-drop M      UI panel height below eye level, metres (default 0.35)\n"
            "  --panel-width M     UI panel width, metres (default 1.0)\n"
            "  --panel-tilt DEG    UI panel tilt (default 20)\n"
            "  --no-controllers    don't let tracked controllers move the mouse or press keys\n"
            "  --test-pointer      no controllers: point into the world where you look (testing)\n"
            "  --no-menus          capture the eyes only (measuring)\n"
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

    for (int i = 1; i < argc; i++) {
        std::string a = argv[i];
        bool hasValue = i + 1 < argc;
        if (a == "--port" && hasValue) port = atoi(argv[++i]);
        else if (a == "--window" && hasValue) options.windowMatch = argv[++i];
        else if (a == "--latency-ms" && hasValue) options.latencyMs = atoi(argv[++i]);
        else if (a == "--panel-distance" && hasValue) options.panelDistance = float(atof(argv[++i]));
        else if (a == "--panel-drop" && hasValue) options.panelDrop = float(atof(argv[++i]));
        else if (a == "--panel-width" && hasValue) options.panelWidth = float(atof(argv[++i]));
        else if (a == "--panel-tilt" && hasValue) options.panelTilt = float(atof(argv[++i]));
        else if (a == "--snapshot" && hasValue) snapshot = argv[++i];
        else if (a == "--verbose") options.verbose = true;
        else if (a == "--no-controllers") options.controllers = false;
        else if (a == "--test-pointer") options.testPointer = true;
        else if (a == "--no-menus") options.menus = false;
        else if (a == "--no-xr") synthetic = true;
        else {
            usage();
            return a == "--help" || a == "-h" ? 0 : 2;
        }
    }

    signal(SIGINT, onSignal);
    signal(SIGTERM, onSignal);

    HttpServer http;
    if (!http.start(port)) return 1;
    fprintf(stderr, "[helper] listening on 127.0.0.1:%d; start Besiege with the Besiege VR mod enabled\n", port);

#ifdef _WIN32
    (void)synthetic;
    (void)snapshot;
    D3D11Backend backend;
    WinInput input;
#else
    if (synthetic) {
        runSynthetic(http, options.windowMatch, snapshot);
        return 0;
    }
    GlX11Backend backend;
    X11Input input;
#endif

    XrHelper xr(backend, &input);
    if (!xr.init(options)) return 1;
    xr.run(http, g_quit);
    return 0;
}
