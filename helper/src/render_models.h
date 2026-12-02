// The runtime's own models of the controllers in use (XR_EXT_interaction_render_model and
// XR_EXT_render_model): a glTF binary per device, the pose of its origin and of its moving
// parts (buttons, sticks, triggers) every frame. The helper only relays them; the mod draws
// them in the game. Runtimes without the extensions (Monado today) get nothing here and the
// mod falls back to its own simple controllers.
#pragma once

#include <openxr/openxr.h>

#include <cstdint>
#include <memory>
#include <string>
#include <vector>

namespace bvr {

// One moving part's pose relative to the model, as the runtime reports it.
struct ModelNodeState {
    XrPosef pose{{0, 0, 0, 1}, {0, 0, 0}};
    bool visible = true;
};

// A hand's model this frame.
struct ModelFrame {
    uint32_t version = 0;  // which asset (see `asset()`); 0: no model for this hand
    bool located = false;
    XrPosef pose{{0, 0, 0, 1}, {0, 0, 0}};
    std::vector<ModelNodeState> nodes;  // in the order of the asset's node names
};

class RenderModels {
public:
    RenderModels();
    ~RenderModels();

    // The extensions this needs, to be enabled at instance creation when offered.
    static const char* const* extensions(size_t& count);

    // False when the instance lacks the extensions; everything else is then a no-op.
    bool init(XrInstance instance, XrSession session);
    void shutdown();

    // (Re)reads which models the runtime has for the hands; call once the action sets are
    // attached and on XR_TYPE_EVENT_DATA_INTERACTION_RENDER_MODELS_CHANGED_EXT.
    void refresh();

    // Each hand's model pose in `space` at `time`, with its moving parts.
    void locate(XrTime time, XrSpace space, ModelFrame out[2]);

    // What the mod downloads once per model: a small header, the animatable node names and
    // the glTF binary (docs/PROTOCOL.md). Empty when the hand has no model.
    std::vector<uint8_t> asset(int hand);

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace bvr
