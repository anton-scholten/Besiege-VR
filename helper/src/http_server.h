// Localhost HTTP endpoint the mod polls (UnityWebRequest is the only network
// API Besiege's mod loader allows). Serves the latest pose, records the layout
// the mod reports. Runs on its own thread.
#pragma once

#include "common.h"
#include "render_models.h"

#include <atomic>
#include <functional>
#include <chrono>
#include <cstdint>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

namespace bvr {

class HttpServer {
public:
    ~HttpServer();

    bool start(int port);
    void stop();

    // Called by the frame loop with each newly predicted pose. `aim`, if not null: a
    // controller points into the world along it.
    void publish(const PoseRecord& record, bool tracking, uint32_t eyeWidth, uint32_t eyeHeight, float refreshHz,
                 const WirePose* aim = nullptr, const WirePose* const* hands = nullptr, uint32_t recenters = 0,
                 const float* walk = nullptr);

    // The runtime's controller models this frame: appended to every pose answer.
    void publishModels(const ModelFrame models[2]);
    // Where `/model?hand=N` gets a hand's model asset from.
    void setModelSource(std::function<std::vector<uint8_t>(int)> source);
    // The headset is gone: answer 503 again until the next publish, so the mod switches VR off.
    void clear();

    Layout layout();
    std::vector<PaneEvent> takeEvents();  // arrange-mode events since the last call
    uint64_t requestCount();

    // Testing reprojection: GET /debug/freeze toggles this; while set, the helper keeps
    // submitting the last eyes with the pose they were rendered at. A runtime that
    // reprojects keeps them fixed in the room as the head turns; one that does not, on the face.
    std::atomic<bool> freezeEyes{false};
    double secondsSinceRequest();

    // One request, without sockets: `target` is the path and query ("/frame?w=..."). Fills
    // `body` and returns the status (200, 503 while there is no pose, 404). The in-game
    // plugin calls this directly (bvr_exchange); the socket server answers through it.
    int handle(const std::string& target, std::vector<uint8_t>& body);

private:
    void run();
    bool respond(intptr_t fd, const std::string& head);

    std::thread thread_;
    std::atomic<bool> running_{false};
    intptr_t listenFd_ = -1;  // a socket descriptor, or a SOCKET on Windows

    std::mutex mutex_;
    uint8_t payload_[kPayloadSize] = {};
    bool havePayload_ = false;
    std::vector<uint8_t> modelTrailer_;
    std::function<std::vector<uint8_t>(int)> modelSource_;
    Layout layout_;
    std::vector<PaneEvent> events_;
    uint64_t requests_ = 0;
    std::chrono::steady_clock::time_point lastRequest_;
};

}  // namespace bvr
