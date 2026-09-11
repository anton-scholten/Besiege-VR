// Localhost HTTP endpoint the mod polls (UnityWebRequest is the only network
// API Besiege's mod loader allows). Serves the latest pose, records the layout
// the mod reports. Runs on its own thread.
#pragma once

#include "common.h"

#include <atomic>
#include <chrono>
#include <cstdint>
#include <mutex>
#include <string>
#include <thread>

namespace bvr {

class HttpServer {
public:
    ~HttpServer();

    bool start(int port);
    void stop();

    // Called by the frame loop with each newly predicted pose. `aim`, if not null: a
    // controller points into the world along it.
    void publish(const PoseRecord& record, bool tracking, uint32_t eyeWidth, uint32_t eyeHeight, float refreshHz,
                 const WirePose* aim = nullptr);

    Layout layout();
    std::vector<PaneEvent> takeEvents();  // arrange-mode events since the last call
    uint64_t requestCount();
    double secondsSinceRequest();

private:
    void run();
    bool respond(intptr_t fd, const std::string& head);

    std::thread thread_;
    std::atomic<bool> running_{false};
    intptr_t listenFd_ = -1;  // a socket descriptor, or a SOCKET on Windows

    std::mutex mutex_;
    uint8_t payload_[kPayloadSize] = {};
    bool havePayload_ = false;
    Layout layout_;
    std::vector<PaneEvent> events_;
    uint64_t requests_ = 0;
    std::chrono::steady_clock::time_point lastRequest_;
};

}  // namespace bvr
