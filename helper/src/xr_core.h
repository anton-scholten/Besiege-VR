// The OpenXR side, independent of platform: session, frame loop, and turning
// captured game frames into a projection layer (the eyes, at the pose they were
// rendered with), a quad layer (the flat UI panel) and a controller cursor.
#pragma once

#include "backend.h"
#include "http_server.h"
#include "input.h"

#include <atomic>
#include <memory>
#include <string>

namespace bvr {

struct XrOptions {
    int latencyMs = -1;          // extra prediction for the game's pose; -1 = one display period
    float panelDistance = 1.1f;  // metres in front of the LOCAL origin
    float panelDrop = 0.35f;     // metres below it
    float panelWidth = 1.0f;     // metres
    float panelTilt = 20.0f;     // degrees, top leaning away
    std::string windowMatch = "besiege";
    bool controllers = true;     // tracked controllers drive the mouse and keys
    bool testPointer = false;    // no controllers: point into the world where the head looks
    bool menus = true;           // capture menu tiles (off: eyes only, for measuring)
    bool runtimeModels = true;   // ask the runtime for its controller models (XR_EXT_render_model)
    bool verbose = false;
};

class XrHelper {
public:
    // `input` may be null: controllers then only point, they do not click.
    XrHelper(Backend& backend, Input* input);
    ~XrHelper();

    // `quit`, if given, ends the wait for a headset early.
    bool init(const XrOptions& options, const std::atomic<bool>* quit = nullptr);
    void run(HttpServer& http, const std::atomic<bool>& quit);

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace bvr
