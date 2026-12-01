#include "render_models.h"

#include <cstdio>
#include <cstring>
#include <mutex>

namespace bvr {

namespace {

const char* const kExtensions[] = {"XR_EXT_uuid", "XR_EXT_render_model", "XR_EXT_interaction_render_model"};

void put32(std::vector<uint8_t>& out, uint32_t v) {
    for (int i = 0; i < 4; i++) out.push_back(uint8_t(v >> (8 * i)));
}

}  // namespace

struct RenderModels::Impl {
    XrInstance instance = XR_NULL_HANDLE;
    XrSession session = XR_NULL_HANDLE;
    bool ready = false;
    XrPath handPath[2] = {XR_NULL_PATH, XR_NULL_PATH};

    PFN_xrCreateRenderModelEXT createModel = nullptr;
    PFN_xrDestroyRenderModelEXT destroyModel = nullptr;
    PFN_xrGetRenderModelPropertiesEXT getProperties = nullptr;
    PFN_xrCreateRenderModelSpaceEXT createSpace = nullptr;
    PFN_xrCreateRenderModelAssetEXT createAsset = nullptr;
    PFN_xrDestroyRenderModelAssetEXT destroyAsset = nullptr;
    PFN_xrGetRenderModelAssetDataEXT getAssetData = nullptr;
    PFN_xrGetRenderModelAssetPropertiesEXT getAssetProperties = nullptr;
    PFN_xrGetRenderModelStateEXT getState = nullptr;
    PFN_xrEnumerateInteractionRenderModelIdsEXT enumerateIds = nullptr;
    PFN_xrGetRenderModelPoseTopLevelUserPathEXT topLevelPath = nullptr;

    struct Hand {
        XrRenderModelIdEXT id = XR_NULL_RENDER_MODEL_ID_EXT;
        XrRenderModelEXT model = XR_NULL_HANDLE;
        XrSpace space = XR_NULL_HANDLE;
        uint32_t nodeCount = 0;
        uint32_t version = 0;
        std::vector<uint8_t> blob;  // guarded by `mutex`
    };
    Hand hands[2];
    uint32_t nextVersion = 1;
    std::mutex mutex;
    std::vector<XrRenderModelNodeStateEXT> states;

    template <typename F>
    bool load(const char* name, F& fn) {
        PFN_xrVoidFunction f = nullptr;
        if (XR_FAILED(xrGetInstanceProcAddr(instance, name, &f)) || !f) return false;
        fn = reinterpret_cast<F>(f);
        return true;
    }

    void release(Hand& h) {
        if (h.space != XR_NULL_HANDLE) xrDestroySpace(h.space);
        if (h.model != XR_NULL_HANDLE) destroyModel(h.model);
        h.space = XR_NULL_HANDLE;
        h.model = XR_NULL_HANDLE;
        h.id = XR_NULL_RENDER_MODEL_ID_EXT;
        h.nodeCount = 0;
        h.version = 0;
        std::lock_guard<std::mutex> lock(mutex);
        h.blob.clear();
    }

    // The model's glTF and node names, packed for the mod.
    bool fetchAsset(Hand& h, const XrUuidEXT& cacheId) {
        XrRenderModelAssetCreateInfoEXT ci{XR_TYPE_RENDER_MODEL_ASSET_CREATE_INFO_EXT};
        ci.cacheId = cacheId;
        XrRenderModelAssetEXT asset = XR_NULL_HANDLE;
        if (XR_FAILED(createAsset(session, &ci, &asset))) return false;

        XrRenderModelAssetDataGetInfoEXT gi{XR_TYPE_RENDER_MODEL_ASSET_DATA_GET_INFO_EXT};
        XrRenderModelAssetDataEXT data{XR_TYPE_RENDER_MODEL_ASSET_DATA_EXT};
        std::vector<uint8_t> glb;
        bool ok = XR_SUCCEEDED(getAssetData(asset, &gi, &data));
        if (ok) {
            glb.resize(data.bufferCountOutput);
            data.bufferCapacityInput = uint32_t(glb.size());
            data.buffer = glb.data();
            ok = XR_SUCCEEDED(getAssetData(asset, &gi, &data));
        }

        std::vector<XrRenderModelAssetNodePropertiesEXT> nodes(h.nodeCount);
        if (ok && h.nodeCount) {
            XrRenderModelAssetPropertiesGetInfoEXT pi{XR_TYPE_RENDER_MODEL_ASSET_PROPERTIES_GET_INFO_EXT};
            XrRenderModelAssetPropertiesEXT props{XR_TYPE_RENDER_MODEL_ASSET_PROPERTIES_EXT};
            props.nodePropertyCount = h.nodeCount;
            props.nodeProperties = nodes.data();
            ok = XR_SUCCEEDED(getAssetProperties(asset, &pi, &props));
        }
        destroyAsset(asset);
        if (!ok) return false;

        // "BVRM", version, node count, node names (64 bytes each), glTF size, glTF.
        std::vector<uint8_t> blob;
        put32(blob, 0x4D525642u);
        put32(blob, h.version);
        put32(blob, h.nodeCount);
        for (const auto& n : nodes) {
            char name[XR_MAX_RENDER_MODEL_ASSET_NODE_NAME_SIZE_EXT] = {};
            memcpy(name, n.uniqueName, sizeof name - 1);
            blob.insert(blob.end(), name, name + sizeof name);
        }
        put32(blob, uint32_t(glb.size()));
        blob.insert(blob.end(), glb.begin(), glb.end());
        std::lock_guard<std::mutex> lock(mutex);
        h.blob.swap(blob);
        return true;
    }

    // Which hand a model belongs to, from the top-level path its pose follows.
    int handOf(XrRenderModelEXT model) {
        XrInteractionRenderModelTopLevelUserPathGetInfoEXT gi{XR_TYPE_INTERACTION_RENDER_MODEL_TOP_LEVEL_USER_PATH_GET_INFO_EXT};
        gi.topLevelUserPathCount = 2;
        gi.topLevelUserPaths = handPath;
        XrPath path = XR_NULL_PATH;
        if (XR_FAILED(topLevelPath(model, &gi, &path))) return -1;
        for (int h = 0; h < 2; h++)
            if (path == handPath[h]) return h;
        return -1;
    }
};

RenderModels::RenderModels() : impl_(new Impl) {}
RenderModels::~RenderModels() { shutdown(); }

const char* const* RenderModels::extensions(size_t& count) {
    count = sizeof kExtensions / sizeof kExtensions[0];
    return kExtensions;
}

bool RenderModels::init(XrInstance instance, XrSession session) {
    Impl& m = *impl_;
    m.instance = instance;
    m.session = session;
    m.ready = m.load("xrCreateRenderModelEXT", m.createModel) && m.load("xrDestroyRenderModelEXT", m.destroyModel) &&
              m.load("xrGetRenderModelPropertiesEXT", m.getProperties) &&
              m.load("xrCreateRenderModelSpaceEXT", m.createSpace) &&
              m.load("xrCreateRenderModelAssetEXT", m.createAsset) &&
              m.load("xrDestroyRenderModelAssetEXT", m.destroyAsset) &&
              m.load("xrGetRenderModelAssetDataEXT", m.getAssetData) &&
              m.load("xrGetRenderModelAssetPropertiesEXT", m.getAssetProperties) &&
              m.load("xrGetRenderModelStateEXT", m.getState) &&
              m.load("xrEnumerateInteractionRenderModelIdsEXT", m.enumerateIds) &&
              m.load("xrGetRenderModelPoseTopLevelUserPathEXT", m.topLevelPath);
    if (!m.ready) return false;
    xrStringToPath(instance, "/user/hand/left", &m.handPath[0]);
    xrStringToPath(instance, "/user/hand/right", &m.handPath[1]);
    return true;
}

void RenderModels::shutdown() {
    Impl& m = *impl_;
    if (!m.ready) return;
    for (auto& h : m.hands) m.release(h);
    m.ready = false;
}

void RenderModels::refresh() {
    Impl& m = *impl_;
    if (!m.ready) return;
    XrInteractionRenderModelIdsEnumerateInfoEXT ei{XR_TYPE_INTERACTION_RENDER_MODEL_IDS_ENUMERATE_INFO_EXT};
    uint32_t count = 0;
    if (XR_FAILED(m.enumerateIds(m.session, &ei, 0, &count, nullptr))) return;
    std::vector<XrRenderModelIdEXT> ids(count);
    if (count && XR_FAILED(m.enumerateIds(m.session, &ei, count, &count, ids.data()))) return;

    bool seen[2] = {false, false};
    for (XrRenderModelIdEXT id : ids) {
        // Already have this one: keep it.
        bool known = false;
        for (int h = 0; h < 2; h++)
            if (m.hands[h].id == id) known = seen[h] = true;
        if (known) continue;

        XrRenderModelCreateInfoEXT ci{XR_TYPE_RENDER_MODEL_CREATE_INFO_EXT};
        ci.renderModelId = id;  // no glTF extensions asked for: plain glTF 2.0 only
        XrRenderModelEXT model = XR_NULL_HANDLE;
        if (XR_FAILED(m.createModel(m.session, &ci, &model))) continue;
        int h = m.handOf(model);
        if (h < 0 || seen[h]) {
            m.destroyModel(model);
            continue;
        }
        Impl::Hand& hand = m.hands[h];
        m.release(hand);
        hand.id = id;
        hand.model = model;
        seen[h] = true;

        XrRenderModelPropertiesGetInfoEXT pgi{XR_TYPE_RENDER_MODEL_PROPERTIES_GET_INFO_EXT};
        XrRenderModelPropertiesEXT props{XR_TYPE_RENDER_MODEL_PROPERTIES_EXT};
        XrRenderModelSpaceCreateInfoEXT si{XR_TYPE_RENDER_MODEL_SPACE_CREATE_INFO_EXT};
        si.renderModel = model;
        hand.version = m.nextVersion++;
        if (XR_FAILED(m.getProperties(model, &pgi, &props)) || XR_FAILED(m.createSpace(m.session, &si, &hand.space))) {
            m.release(hand);
            continue;
        }
        hand.nodeCount = props.animatableNodeCount;
        if (!m.fetchAsset(hand, props.cacheId)) {
            fprintf(stderr, "[helper] %s controller model: runtime gave no asset\n", h == 0 ? "left" : "right");
            m.release(hand);
            continue;
        }
        size_t bytes;
        {
            std::lock_guard<std::mutex> lock(m.mutex);
            bytes = hand.blob.size();
        }
        fprintf(stderr, "[helper] %s controller model: %zu KB glTF, %u moving parts\n", h == 0 ? "left" : "right",
                bytes / 1024, hand.nodeCount);
    }
    for (int h = 0; h < 2; h++)
        if (!seen[h] && m.hands[h].model != XR_NULL_HANDLE) m.release(m.hands[h]);
}

void RenderModels::locate(XrTime time, XrSpace space, ModelFrame out[2]) {
    Impl& m = *impl_;
    for (int h = 0; h < 2; h++) {
        ModelFrame& f = out[h];
        Impl::Hand& hand = m.hands[h];
        f = ModelFrame{};
        if (!m.ready || hand.model == XR_NULL_HANDLE) continue;
        f.version = hand.version;

        XrSpaceLocation loc{XR_TYPE_SPACE_LOCATION};
        const XrSpaceLocationFlags need = XR_SPACE_LOCATION_POSITION_VALID_BIT | XR_SPACE_LOCATION_ORIENTATION_VALID_BIT;
        if (XR_SUCCEEDED(xrLocateSpace(hand.space, space, time, &loc)) && (loc.locationFlags & need) == need) {
            f.located = true;
            f.pose = loc.pose;
        }

        if (!hand.nodeCount) continue;
        m.states.resize(hand.nodeCount);
        XrRenderModelStateGetInfoEXT gi{XR_TYPE_RENDER_MODEL_STATE_GET_INFO_EXT};
        gi.displayTime = time;
        XrRenderModelStateEXT state{XR_TYPE_RENDER_MODEL_STATE_EXT};
        state.nodeStateCount = hand.nodeCount;
        state.nodeStates = m.states.data();
        if (XR_FAILED(m.getState(hand.model, &gi, &state))) continue;
        f.nodes.resize(hand.nodeCount);
        for (uint32_t i = 0; i < hand.nodeCount; i++) {
            f.nodes[i].pose = m.states[i].nodePose;
            f.nodes[i].visible = m.states[i].isVisible == XR_TRUE;
        }
    }
}

std::vector<uint8_t> RenderModels::asset(int hand) {
    Impl& m = *impl_;
    if (hand < 0 || hand > 1) return {};
    std::lock_guard<std::mutex> lock(m.mutex);
    return m.hands[hand].blob;
}

}  // namespace bvr
