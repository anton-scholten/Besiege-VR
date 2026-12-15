// The OpenXR side, independent of platform: session, frame loop, and turning
// captured game frames into a projection layer (the eyes, at the pose they were
// rendered with), a quad layer (the flat UI panel) and a controller cursor.
#pragma once

#include "backend.h"
#include "link.h"
#include "input.h"

#include <atomic>
#include <memory>
#include <string>

namespace bvr {

struct XrOptions {
    int eyeWidth = 0, eyeHeight = 0;  // eye-size=WxH: render eyes this size instead of the runtime's (measuring)
    int latencyMs = -1;          // how far ahead the game's pose is predicted; -1 = one display period, -2 = as far as measured
    float panelDistance = 1.1f;  // metres in front of the LOCAL origin
    float panelDrop = 0.35f;     // metres below it
    float panelWidth = 1.0f;     // metres
    float panelTilt = 20.0f;     // degrees, top leaning away
    std::string windowMatch = "besiege";
    bool controllers = true;     // tracked controllers drive the mouse and keys
    bool testSway = false;       // test: the head turns to and fro by itself (locate)
    bool testPointer = false;    // no controllers: point into the world where the head looks
    bool menus = true;           // capture menu tiles (off: eyes only, for measuring)
    // Ask the runtime for its controller models (XR_EXT_render_model). Off by default: the mod
    // draws no controllers unless drawControllers is set (they lagged the hand and helped little).
    bool runtimeModels = true;   // the runtime's own controller models when drawn (no-runtime-models: the stand-in)
    bool verbose = false;
    // Eyes as one far quad layer per eye, placed in the room where that eye's view was when
    // drawn, so the runtime holds them still as the head turns. Off: a projection layer,
    // which SteamVR on Linux/NVIDIA shows at the head instead of reprojecting.
    bool eyeQuads = true;
    // Eye quads at the mod's focus depth instead of far away: corrects head movement for
    // near content, but SteamVR then drew them over nearer menus (flicker as the head moved).
    bool eyeQuadsAtFocus = false;
};

class XrHelper {
public:
    // `input` may be null: controllers then only point, they do not click.
    XrHelper(Backend& backend, Input* input);
    ~XrHelper();

    // `quit`, if given, ends the wait for a headset early.
    bool init(const XrOptions& options, const std::atomic<bool>* quit = nullptr);
    void run(Link& http, const std::atomic<bool>& quit);

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace bvr
