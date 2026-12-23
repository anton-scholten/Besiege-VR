#include "link.h"

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

namespace bvr {

namespace {

void put32(uint8_t* p, uint32_t v) { memcpy(p, &v, 4); }
void putF(uint8_t* p, float v) { memcpy(p, &v, 4); }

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
                    if (parentAt != std::string::npos) {
                        size_t softAt = item.find(',', parentAt + 1);
                        p.parent = item.substr(parentAt + 1, softAt == std::string::npos ? std::string::npos : softAt - parentAt - 1);
                        // Then optionally flags: 1 soft key, 2 left eye only, 4 right eye only,
                        // 8 linear key (alpha is the brightness: the value ruler), 16 solid (opaque but
                        // at its corners: the skin lists).
                        int flags = softAt != std::string::npos ? atoi(item.c_str() + softAt + 1) : 0;
                        p.softKey = (flags & 1) != 0;
                        p.eyeOnly = (flags & 2) ? 1 : (flags & 4) ? 2 : 0;
                        p.linearKey = (flags & 8) != 0;
                        p.solid = (flags & 16) != 0;
                        p.big = (flags & 32) != 0;   // a popup shown twice as large again (the Paint tool's skin list)
                        // Then optionally ",ax,ay": a popup's anchor, the point it grows from.
                        size_t axAt = softAt == std::string::npos ? std::string::npos : item.find(',', softAt + 1);
                        size_t ayAt = axAt == std::string::npos ? std::string::npos : item.find(',', axAt + 1);
                        if (ayAt != std::string::npos) {
                            p.anchorX = float(atof(item.c_str() + axAt + 1));
                            p.anchorY = float(atof(item.c_str() + ayAt + 1));
                        }
                    }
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
        else if (k == "n") {
            parsePanes(v, l.panes);
        } else if (k == "lh") {
            l.leftHanded = v == "1";
        } else if (k == "kl") {
            l.keyListen = v == "1";
        } else if (k == "m") {
            if (sscanf(v.c_str(), "%d,%d", &l.pointerX, &l.pointerY) != 2) l.pointerX = l.pointerY = -1;
        } else if (k == "b") {
            l.loading = v == "1";
        } else if (k == "hv") {
            float s = float(atof(v.c_str()));
            l.vibration = s < 0 ? 0 : s > 1 ? 1 : s;
        } else if (k == "o") {
            float o = float(atof(v.c_str()));
            l.menuOpacity = o < 0 ? 0 : o > 1 ? 1 : o;
        } else if (k == "rh") {
            float d = float(atof(v.c_str()));
            l.worldHit = d > 0 ? d : 0;
        } else if (k == "ra") {
            float a = 0, b = 0;
            if (sscanf(v.c_str(), "%f,%f", &a, &b) == 2) {
                l.handHit[0] = a > 0 ? a : 0;
                l.handHit[1] = b > 0 ? b : 0;
            }
        } else if (k == "mb") {
            l.menuBlur = v == "1";
        } else if (k == "u") {
            l.uiSerial = uint32_t(strtoul(v.c_str(), nullptr, 10));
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

void Link::publish(const PoseRecord& record, bool tracking, uint32_t eyeWidth, uint32_t eyeHeight, float refreshHz,
                         const WirePose* aim, const WirePose* const* hands, uint32_t recenters, const float* walk,
                   const float* orbit, const float* knob, const WirePose* const* aims, uint32_t barFlags, uint32_t keys, float recenterSeconds, uint32_t pad, float dragX, const uint8_t* bound, const uint8_t* analog) {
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
    if (orbit) {
        flags |= kFlagOrbit;
        putF(p + 204, orbit[0]);
        putF(p + 208, orbit[1]);
    }
    if (knob) {
        flags |= kFlagKnob;
        putF(p + 212, knob[0]);
    }
    for (int h = 0; h < 2; h++) {
        if (!aims || !aims[h]) continue;
        flags |= h == 0 ? kFlagLeftAim : kFlagRightAim;
        for (int k = 0; k < 3; k++) putF(p + 216 + 28 * h + 4 * k, aims[h]->pos[k]);
        for (int k = 0; k < 4; k++) putF(p + 228 + 28 * h + 4 * k, aims[h]->ori[k]);
    }
    flags |= barFlags & (kFlagOnBar | kFlagOnSkins | kFlagOnKeyboard);
    put32(p + 272, keys);
    putF(p + 276, recenterSeconds);
    put32(p + 280, pad);
    putF(p + 284, dragX);
    if (bound) {
        flags |= kFlagBindings;
        memcpy(p + 288, bound, 28);
    }
    if (analog) memcpy(p + 316, analog, 12);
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

void Link::publishModels(const ModelFrame models[2]) {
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

void Link::publishPreview(bool valid, const XrPosef& pose, float width, float height) {
    // "BVRP", flags (bit 0: shown), the quad's centre pose, its width and height: 44 bytes, always last.
    std::vector<uint8_t> t;
    appendU32(t, 0x50525642u);
    appendU32(t, valid ? 1u : 0u);
    appendPose(t, pose);
    appendF(t, width);
    appendF(t, height);
    std::lock_guard<std::mutex> lock(mutex_);
    previewTrailer_.swap(t);
}

void Link::setModelSource(std::function<std::vector<uint8_t>(int)> source) {
    std::lock_guard<std::mutex> lock(mutex_);
    modelSource_ = std::move(source);
}

void Link::clear() {
    std::lock_guard<std::mutex> lock(mutex_);
    havePayload_ = false;
    modelTrailer_.clear();
    previewTrailer_.clear();
    modelSource_ = nullptr;
}

Layout Link::layout() {
    std::lock_guard<std::mutex> lock(mutex_);
    return layout_;
}

std::vector<PaneEvent> Link::takeEvents() {
    std::lock_guard<std::mutex> lock(mutex_);
    std::vector<PaneEvent> out;
    out.swap(events_);
    return out;
}

void Link::addPulse(const HapticPulse& pulse) {
    std::lock_guard<std::mutex> lock(mutex_);
    if (pulses_.size() < 64) pulses_.push_back(pulse);   // no headset: nobody takes them
}

std::vector<HapticPulse> Link::takePulses() {
    std::lock_guard<std::mutex> lock(mutex_);
    std::vector<HapticPulse> out;
    out.swap(pulses_);
    return out;
}

uint64_t Link::requestCount() {
    std::lock_guard<std::mutex> lock(mutex_);
    return requests_;
}

double Link::secondsSinceRequest() {
    std::lock_guard<std::mutex> lock(mutex_);
    if (requests_ == 0) return 1e9;
    return std::chrono::duration<double>(std::chrono::steady_clock::now() - lastRequest_).count();
}

int Link::handle(const std::string& target, std::vector<uint8_t>& body) {
    body.clear();
    std::string path = target, query;
    size_t q = target.find('?');
    if (q != std::string::npos) {
        path = target.substr(0, q);
        query = target.substr(q + 1);
    }

    if (path == "/frame") {
        // Every request is answered, so every event in one is seen exactly once.
        Layout parsed;
        std::vector<PaneEvent> events;
        parseQuery(query, parsed, events);
        std::lock_guard<std::mutex> lock(mutex_);
        layout_ = std::move(parsed);
        events_.insert(events_.end(), events.begin(), events.end());
        lastRequest_ = std::chrono::steady_clock::now();
        requests_++;
        if (!havePayload_) return 503;
        body.assign(payload_, payload_ + kPayloadSize);
        body.insert(body.end(), modelTrailer_.begin(), modelTrailer_.end());
        body.insert(body.end(), previewTrailer_.begin(), previewTrailer_.end());
        return 200;
    }

    if (path == "/debug/freeze") {
        bool now = !freezeEyes.load();
        freezeEyes = now;
        fprintf(stderr, "[vr] eyes %s\n", now ? "frozen (reprojection test)" : "live again");
        std::string text = now ? "frozen\n" : "live\n";
        body.assign(text.begin(), text.end());
        return 200;
    }

    if (path == "/model") {
        // A hand's controller model, fetched once per version (docs/PROTOCOL.md).
        int hand = query.find("hand=1") != std::string::npos ? 1 : 0;
        std::function<std::vector<uint8_t>(int)> source;
        {
            std::lock_guard<std::mutex> lock(mutex_);
            source = modelSource_;
        }
        body = source ? source(hand) : std::vector<uint8_t>();
        if (!body.empty()) return 200;
    }

    std::string text = path == "/" ? "Besiege VR\n" : "not found\n";
    body.assign(text.begin(), text.end());
    return path == "/" ? 200 : 404;
}

}  // namespace bvr
