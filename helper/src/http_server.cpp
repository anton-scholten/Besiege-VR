#include "http_server.h"

#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <ws2tcpip.h>
#else
#include <arpa/inet.h>
#include <errno.h>
#include <fcntl.h>
#include <netinet/in.h>
#include <netinet/tcp.h>
#include <poll.h>
#include <sys/socket.h>
#include <unistd.h>
#endif

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

namespace bvr {

namespace {

#ifdef _WIN32
using Socket = SOCKET;
using PollFd = WSAPOLLFD;
constexpr int kNoSignal = 0;
bool netInit() {
    WSADATA data;
    return WSAStartup(MAKEWORD(2, 2), &data) == 0;
}
void closeSocket(intptr_t fd) { closesocket(Socket(fd)); }
void setNonBlocking(intptr_t fd) {
    u_long on = 1;
    ioctlsocket(Socket(fd), FIONBIO, &on);
}
int pollSockets(PollFd* fds, size_t n, int timeoutMs) { return WSAPoll(fds, ULONG(n), timeoutMs); }
bool validSocket(intptr_t fd) { return Socket(fd) != INVALID_SOCKET; }
#else
using Socket = int;
using PollFd = pollfd;
constexpr int kNoSignal = MSG_NOSIGNAL;
bool netInit() { return true; }
void closeSocket(intptr_t fd) { close(int(fd)); }
void setNonBlocking(intptr_t fd) { fcntl(int(fd), F_SETFL, fcntl(int(fd), F_GETFL) | O_NONBLOCK); }
int pollSockets(PollFd* fds, size_t n, int timeoutMs) { return poll(fds, nfds_t(n), timeoutMs); }
bool validSocket(intptr_t fd) { return fd >= 0; }
#endif

void put32(uint8_t* p, uint32_t v) { memcpy(p, &v, 4); }
void putF(uint8_t* p, float v) { memcpy(p, &v, 4); }

bool sendAll(intptr_t fd, const char* data, size_t size) {
    while (size > 0) {
        auto n = send(Socket(fd), data, int(size), kNoSignal);
        if (n <= 0) return false;
        data += n;
        size -= size_t(n);
    }
    return true;
}

void parseRect(const std::string& s, Rect& r) {
    if (sscanf(s.c_str(), "%d,%d,%d,%d", &r.x, &r.y, &r.w, &r.h) != 4) r = Rect{};
}

// "Name,x,y,w,h,v,ax,ay,aw,ah;..." (or without the atlas rect, from protocol v1)
void parsePanes(const std::string& v, std::vector<Pane>& panes) {
    size_t pos = 0;
    while (pos < v.size()) {
        size_t end = v.find(';', pos);
        if (end == std::string::npos) end = v.size();
        std::string item = v.substr(pos, end - pos);
        pos = end + 1;
        size_t comma = item.find(',');
        if (comma == 0 || comma == std::string::npos) continue;
        Pane p;
        p.name = item.substr(0, comma);
        int pinned = 0;
        int n = sscanf(item.c_str() + comma + 1, "%d,%d,%d,%d,%d,%d,%d,%d,%d", &p.rect.x, &p.rect.y, &p.rect.w, &p.rect.h,
                       &pinned, &p.atlas.x, &p.atlas.y, &p.atlas.w, &p.atlas.h);
        if ((n != 5 && n != 9) || p.rect.empty()) continue;
        if (n == 5 || p.atlas.empty()) p.atlas = p.rect;
        p.viewPinned = pinned != 0;
        // Optional, after the tile: ",group,order" for a button (protocol v2 additions).
        if (n == 9) {
            size_t at = comma;
            for (int skip = 0; skip < 9 && at != std::string::npos; skip++) at = item.find(',', at + 1);
            if (at != std::string::npos) {
                size_t next = item.find(',', at + 1);
                p.group = item.substr(at + 1, next == std::string::npos ? std::string::npos : next - at - 1);
                if (next != std::string::npos) p.order = atoi(item.c_str() + next + 1);
                // Then ",lift,parent": drawn a little in front of that menu (VrFanUi.Raised).
                size_t liftAt = next == std::string::npos ? std::string::npos : item.find(',', next + 1);
                if (liftAt != std::string::npos) {
                    p.keyed = true;
                    p.lift = atoi(item.c_str() + liftAt + 1);
                    size_t parentAt = item.find(',', liftAt + 1);
                    if (parentAt != std::string::npos) p.parent = item.substr(parentAt + 1);
                }
            }
        }
        panes.push_back(p);
    }
}

void parseQuery(const std::string& query, Layout& l, std::vector<PaneEvent>& events) {
    size_t pos = 0;
    while (pos < query.size()) {
        size_t amp = query.find('&', pos);
        if (amp == std::string::npos) amp = query.size();
        std::string kv = query.substr(pos, amp - pos);
        pos = amp + 1;
        size_t eq = kv.find('=');
        if (eq == std::string::npos) continue;
        std::string k = kv.substr(0, eq), v = kv.substr(eq + 1);
        if (k == "w") l.winW = atoi(v.c_str());
        else if (k == "h") l.winH = atoi(v.c_str());
        else if (k == "l") parseRect(v, l.left);
        else if (k == "r") parseRect(v, l.right);
        else if (k == "p") parseRect(v, l.panel);
        else if (k == "s") {
            if (sscanf(v.c_str(), "%d,%d,%d,%d", &l.stampX, &l.stampY, &l.cell, &l.bits) != 4) l.bits = 0;
        } else if (k == "n") {
            parsePanes(v, l.panes);
        } else if (k == "a") {
            l.arrange = v == "1";
        } else if (k == "m") {
            if (sscanf(v.c_str(), "%d,%d", &l.pointerX, &l.pointerY) != 2) l.pointerX = l.pointerY = -1;
        } else if (k == "d") {
            size_t comma = v.find(',');
            PaneEvent e;
            e.kind = PaneEvent::Drag;
            if (comma != std::string::npos && sscanf(v.c_str() + comma + 1, "%d,%d", &e.dx, &e.dy) == 2) {
                e.name = v.substr(0, comma);
                events.push_back(e);
            }
        } else if (k == "t" && !v.empty()) {
            PaneEvent e;
            e.kind = PaneEvent::TogglePin;
            e.name = v;
            events.push_back(e);
        } else if (k == "f") {
            l.focus = float(atof(v.c_str()));
        } else if (k == "z" && v == "1") {
            PaneEvent e;
            e.kind = PaneEvent::Reset;
            events.push_back(e);
        }
    }
}

}  // namespace

HttpServer::~HttpServer() { stop(); }

bool HttpServer::start(int port) {
    if (!netInit()) {
        fprintf(stderr, "[helper] networking unavailable\n");
        return false;
    }
    listenFd_ = intptr_t(socket(AF_INET, SOCK_STREAM, 0));
    if (!validSocket(listenFd_)) {
        fprintf(stderr, "[helper] cannot create a socket\n");
        return false;
    }
    int one = 1;
    setsockopt(Socket(listenFd_), SOL_SOCKET, SO_REUSEADDR, (const char*)&one, sizeof one);
    sockaddr_in addr{};
    addr.sin_family = AF_INET;
    addr.sin_port = htons(uint16_t(port));
    addr.sin_addr.s_addr = htonl(INADDR_LOOPBACK);  // never reachable from the network
    if (bind(Socket(listenFd_), (sockaddr*)&addr, sizeof addr) < 0 || listen(Socket(listenFd_), 8) < 0) {
        fprintf(stderr, "[helper] cannot listen on 127.0.0.1:%d; is another helper running?\n", port);
        closeSocket(listenFd_);
        listenFd_ = -1;
        return false;
    }
    setNonBlocking(listenFd_);
    running_ = true;
    thread_ = std::thread(&HttpServer::run, this);
    return true;
}

void HttpServer::stop() {
    if (!running_.exchange(false)) return;
    thread_.join();
    closeSocket(listenFd_);
    listenFd_ = -1;
}

void HttpServer::publish(const PoseRecord& record, bool tracking, uint32_t eyeWidth, uint32_t eyeHeight, float refreshHz,
                         const WirePose* aim, const WirePose* const* hands, uint32_t recenters, const float* walk) {
    uint8_t p[kPayloadSize] = {};
    put32(p, kMagic);
    put32(p + 4, record.id);
    uint32_t flags = (tracking ? kFlagTracking : 0) | (aim ? kFlagPointer : 0);
    for (int h = 0; h < 2; h++) {
        if (!hands || !hands[h]) continue;
        flags |= h == 0 ? kFlagLeftHand : kFlagRightHand;
        for (int k = 0; k < 3; k++) putF(p + 140 + 28 * h + 4 * k, hands[h]->pos[k]);
        for (int k = 0; k < 4; k++) putF(p + 152 + 28 * h + 4 * k, hands[h]->ori[k]);
    }
    flags |= (recenters & 0xFFu) << 8;  // bits 8-15: the runtime recentred this many times (mod 256)
    if (walk) {
        flags |= kFlagWalk;
        putF(p + 196, walk[0]);
        putF(p + 200, walk[1]);
    }
    put32(p + 8, flags);
    if (aim) {
        for (int k = 0; k < 3; k++) putF(p + 112 + 4 * k, aim->pos[k]);
        for (int k = 0; k < 4; k++) putF(p + 124 + 4 * k, aim->ori[k]);
    }
    put32(p + 12, eyeWidth);
    put32(p + 16, eyeHeight);
    putF(p + 20, refreshHz);
    for (int e = 0; e < 2; e++) {
        uint8_t* o = p + 24 + e * 44;
        for (int k = 0; k < 3; k++) putF(o + 4 * k, record.eye[e].pos[k]);
        for (int k = 0; k < 4; k++) putF(o + 12 + 4 * k, record.eye[e].ori[k]);
        for (int k = 0; k < 4; k++) putF(o + 28 + 4 * k, record.eye[e].fov[k]);
    }
    std::lock_guard<std::mutex> lock(mutex_);
    memcpy(payload_, p, kPayloadSize);
    havePayload_ = true;
}

namespace {

void appendU32(std::vector<uint8_t>& out, uint32_t v) {
    for (int i = 0; i < 4; i++) out.push_back(uint8_t(v >> (8 * i)));
}

void appendF(std::vector<uint8_t>& out, float f) {
    uint32_t v;
    memcpy(&v, &f, 4);
    appendU32(out, v);
}

void appendPose(std::vector<uint8_t>& out, const XrPosef& p) {
    appendF(out, p.position.x), appendF(out, p.position.y), appendF(out, p.position.z);
    appendF(out, p.orientation.x), appendF(out, p.orientation.y), appendF(out, p.orientation.z), appendF(out, p.orientation.w);
}

}  // namespace

void HttpServer::publishModels(const ModelFrame models[2]) {
    // "BVRH", then per hand: model version (0: none), flags (bit 0: located), pose,
    // node count, and per node its pose and visibility. docs/PROTOCOL.md.
    std::vector<uint8_t> t;
    appendU32(t, 0x48525642u);
    for (int h = 0; h < 2; h++) {
        const ModelFrame& f = models[h];
        appendU32(t, f.version);
        appendU32(t, f.located ? 1u : 0u);
        appendPose(t, f.pose);
        appendU32(t, uint32_t(f.nodes.size()));
        for (const ModelNodeState& n : f.nodes) {
            appendPose(t, n.pose);
            appendU32(t, n.visible ? 1u : 0u);
        }
    }
    std::lock_guard<std::mutex> lock(mutex_);
    modelTrailer_.swap(t);
}

void HttpServer::setModelSource(std::function<std::vector<uint8_t>(int)> source) {
    std::lock_guard<std::mutex> lock(mutex_);
    modelSource_ = std::move(source);
}

void HttpServer::clear() {
    std::lock_guard<std::mutex> lock(mutex_);
    havePayload_ = false;
    modelTrailer_.clear();
    modelSource_ = nullptr;
}

Layout HttpServer::layout() {
    std::lock_guard<std::mutex> lock(mutex_);
    return layout_;
}

std::vector<PaneEvent> HttpServer::takeEvents() {
    std::lock_guard<std::mutex> lock(mutex_);
    std::vector<PaneEvent> out;
    out.swap(events_);
    return out;
}

uint64_t HttpServer::requestCount() {
    std::lock_guard<std::mutex> lock(mutex_);
    return requests_;
}

double HttpServer::secondsSinceRequest() {
    std::lock_guard<std::mutex> lock(mutex_);
    if (requests_ == 0) return 1e9;
    return std::chrono::duration<double>(std::chrono::steady_clock::now() - lastRequest_).count();
}

void HttpServer::run() {
    struct Client {
        intptr_t fd;
        std::string buffer;
    };
    std::vector<Client> clients;
    std::vector<PollFd> fds;

    while (running_) {
        fds.clear();
        PollFd listening{};
        listening.fd = Socket(listenFd_);
        listening.events = POLLIN;
        fds.push_back(listening);
        for (const Client& c : clients) {
            PollFd pf{};
            pf.fd = Socket(c.fd);
            pf.events = POLLIN;
            fds.push_back(pf);
        }
        if (pollSockets(fds.data(), fds.size(), 100) <= 0) continue;

        for (size_t i = 0; i < clients.size(); i++) {
            if (!(fds[i + 1].revents & (POLLIN | POLLHUP | POLLERR))) continue;
            Client& c = clients[i];
            char chunk[4096];
            auto n = recv(Socket(c.fd), chunk, sizeof chunk, 0);
            bool keep = n > 0;
            if (keep) c.buffer.append(chunk, size_t(n));
            size_t end;
            while (keep && (end = c.buffer.find("\r\n\r\n")) != std::string::npos) {
                std::string head = c.buffer.substr(0, end);
                c.buffer.erase(0, end + 4);
                keep = respond(c.fd, head);
            }
            if (!keep || c.buffer.size() > 65536) {
                closeSocket(c.fd);
                c.fd = -1;
            }
        }
        for (size_t i = clients.size(); i-- > 0;)
            if (clients[i].fd == -1) clients.erase(clients.begin() + long(i));

        if (fds[0].revents & POLLIN) {
            for (;;) {
                intptr_t fd = intptr_t(accept(Socket(listenFd_), nullptr, nullptr));
                if (!validSocket(fd)) break;
                int one = 1;
                setsockopt(Socket(fd), IPPROTO_TCP, TCP_NODELAY, (const char*)&one, sizeof one);
                clients.push_back(Client{fd, {}});
            }
        }
    }
    for (const Client& c : clients) closeSocket(c.fd);
}

bool HttpServer::respond(intptr_t fd, const std::string& head) {
    size_t sp1 = head.find(' ');
    size_t sp2 = sp1 == std::string::npos ? std::string::npos : head.find(' ', sp1 + 1);
    if (sp2 == std::string::npos) return false;
    std::string target = head.substr(sp1 + 1, sp2 - sp1 - 1);
    bool closeAfter = head.find("onnection: close") != std::string::npos;

    std::string path = target, query;
    size_t q = target.find('?');
    if (q != std::string::npos) {
        path = target.substr(0, q);
        query = target.substr(q + 1);
    }

    char header[256];
    if (path == "/frame") {
        std::vector<uint8_t> body(kPayloadSize);
        bool have;
        {
            // Every request is answered, so every event in one is seen exactly once.
            Layout parsed;
            std::vector<PaneEvent> events;
            parseQuery(query, parsed, events);
            std::lock_guard<std::mutex> lock(mutex_);
            layout_ = std::move(parsed);
            events_.insert(events_.end(), events.begin(), events.end());
            lastRequest_ = std::chrono::steady_clock::now();
            requests_++;
            have = havePayload_;
            memcpy(body.data(), payload_, kPayloadSize);
            body.insert(body.end(), modelTrailer_.begin(), modelTrailer_.end());
        }
        if (have) {
            int n = snprintf(header, sizeof header,
                             "HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\n"
                             "Content-Length: %u\r\nCache-Control: no-store\r\n\r\n", unsigned(body.size()));
            return sendAll(fd, header, size_t(n)) && sendAll(fd, (const char*)body.data(), body.size()) && !closeAfter;
        }
        const char* busy = "HTTP/1.1 503 Service Unavailable\r\nContent-Length: 0\r\n\r\n";
        return sendAll(fd, busy, strlen(busy)) && !closeAfter;
    }

    if (path == "/debug/freeze") {
        bool now = !freezeEyes.load();
        freezeEyes = now;
        fprintf(stderr, "[helper] eyes %s\n", now ? "frozen (reprojection test)" : "live again");
        std::string text = now ? "frozen\n" : "live\n";
        char head[160];
        int n = snprintf(head, sizeof head, "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: %u\r\n\r\n",
                         unsigned(text.size()));
        return sendAll(fd, head, size_t(n)) && sendAll(fd, text.data(), text.size()) && !closeAfter;
    }

    if (path == "/model") {
        // A hand's controller model, fetched once per version (docs/PROTOCOL.md).
        int hand = query.find("hand=1") != std::string::npos ? 1 : 0;
        std::function<std::vector<uint8_t>(int)> source;
        {
            std::lock_guard<std::mutex> lock(mutex_);
            source = modelSource_;
        }
        std::vector<uint8_t> blob = source ? source(hand) : std::vector<uint8_t>();
        if (!blob.empty()) {
            int n = snprintf(header, sizeof header,
                             "HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\n"
                             "Content-Length: %u\r\nCache-Control: no-store\r\n\r\n", unsigned(blob.size()));
            return sendAll(fd, header, size_t(n)) && sendAll(fd, (const char*)blob.data(), blob.size()) && !closeAfter;
        }
    }

    std::string text = path == "/" ? "Besiege VR helper\n" : "not found\n";
    int n = snprintf(header, sizeof header, "HTTP/1.1 %s\r\nContent-Type: text/plain\r\nContent-Length: %u\r\n\r\n",
                     path == "/" ? "200 OK" : "404 Not Found", unsigned(text.size()));
    return sendAll(fd, header, size_t(n)) && sendAll(fd, text.data(), text.size()) && !closeAfter;
}

}  // namespace bvr
