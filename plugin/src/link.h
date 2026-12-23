// What the mod and the frame loop exchange (docs/PROTOCOL.md): the latest predicted
// pose goes to the mod, the layout and menu events it reports come back. The mod asks
// once a frame through bvr_request (plugin.cpp); the paths and answers are those of the
// HTTP endpoint this was while the OpenXR side ran as a separate program.
#pragma once

#include "common.h"
#include "render_models.h"

#include <atomic>
#include <functional>
#include <chrono>
#include <cstdint>
#include <mutex>
#include <string>
#include <vector>

namespace bvr {

class Link {
public:
    // Called by the frame loop with each newly predicted pose. `aim`, if not null: a
    // controller points into the world along it.
    void publish(const PoseRecord& record, bool tracking, uint32_t eyeWidth, uint32_t eyeHeight, float refreshHz,
                 const WirePose* aim = nullptr, const WirePose* const* hands = nullptr, uint32_t recenters = 0,
                 const float* walk = nullptr, const float* orbit = nullptr,
                 const float* knob = nullptr, const WirePose* const* aims = nullptr, uint32_t barFlags = 0, uint32_t keys = 0, float recenterSeconds = 0, uint32_t pad = 0, float dragX = -1e9f, const uint8_t* bound = nullptr, const uint8_t* analog = nullptr);

    // The runtime's controller models this frame: appended to every pose answer.
    void publishModels(const ModelFrame models[2]);
    // Where the model preview's quad is this frame (`valid` false: none shown): appended last.
    void publishPreview(bool valid, const XrPosef& pose, float width, float height);
    // Where `/model?hand=N` gets a hand's model asset from.
    void setModelSource(std::function<std::vector<uint8_t>(int)> source);
    // The headset is gone: answer 503 again until the next publish, so the mod switches VR off.
    void clear();

    Layout layout();
    std::vector<PaneEvent> takeEvents();  // arrange-mode events since the last call
    // Vibrations the mod asks for (any thread), and those since the last call for the frame loop.
    void addPulse(const HapticPulse& pulse);
    std::vector<HapticPulse> takePulses();
    uint64_t requestCount();

    // Testing reprojection: /debug/freeze (`vr freeze`) toggles this; while set, the plugin keeps
    // submitting the last eyes with the pose they were rendered at. A runtime that
    // reprojects keeps them fixed in the room as the head turns; one that does not, on the face.
    std::atomic<bool> freezeEyes{false};
    double secondsSinceRequest();

    // One request: `target` is the path and query ("/frame?w=..."). Fills `body` and
    // returns the status (200, 503 while there is no pose, 404).
    int handle(const std::string& target, std::vector<uint8_t>& body);

private:
    std::mutex mutex_;
    uint8_t payload_[kPayloadSize] = {};
    bool havePayload_ = false;
    std::vector<uint8_t> modelTrailer_;
    std::vector<uint8_t> previewTrailer_;
    std::function<std::vector<uint8_t>(int)> modelSource_;
    Layout layout_;
    std::vector<PaneEvent> events_;
    std::vector<HapticPulse> pulses_;
    uint64_t requests_ = 0;
    std::chrono::steady_clock::time_point lastRequest_;
};

}  // namespace bvr
