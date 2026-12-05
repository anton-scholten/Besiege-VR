// Inside the game (Linux, OpenGL): the eyes and menus come straight from Unity's GL context,
// not from a window capture. plugin.cpp drives it.
//
// Unity's render thread, at the end of each composited frame (GL.IssuePluginEvent from the
// mod's VrCompositor), copies the back buffer, flipped so rows run top-down like the window,
// into one of three hand-off textures and fences it; the pose id the eyes were rendered with
// travels beside it. The frame thread has its own GL context sharing Unity's textures, takes
// the newest hand-off texture as the eyes' staging texture, and about 30 times a second reads
// the menus' area of it back for the same tile logic the window capture used.
#pragma once

#include "backend.h"

#include <atomic>
#include <memory>

namespace bvr {

// Unity's side: called on Unity's threads by plugin.cpp.
namespace unitygl {
// Render thread, from GL.IssuePluginEvent: 0 records Unity's context, n > 0 copies frame n.
void onRenderEvent(int eventId);
// Main thread, after the compositor drew: the eyes in the back buffer were rendered with
// `poseId`, the window is w x h, drawn by `layout`. Returns the event id to issue.
int queueFrame(uint32_t poseId, int w, int h, int eyeW, int eyeH, const Layout& layout);
// Unity's GL context has been seen on the render thread.
bool haveContext();
}  // namespace unitygl

class UnityGlBackend : public Backend {
public:
    // `quit` ends the wait for Unity's context early.
    explicit UnityGlBackend(const std::atomic<bool>* quit);
    ~UnityGlBackend() override;

    const char* extension() const override;
    bool createDevice(XrInstance instance, XrSystemId system) override;
    const XrBaseInStructure* binding() const override;
    std::vector<int64_t> formats() const override;
    bool images(XrSwapchain swapchain, std::vector<uint64_t>& out) override;
    void startCapture(Link& http, const std::string& windowMatch, bool menus = true) override;
    void stopCapture() override;
    uintptr_t window() const override;
    bool takeEyes(uint32_t& id, Layout& layout) override;
    bool takePanel(Layout& layout) override;
    void copyEyes(const Rect& rect, uint64_t image) override;
    void backSide(uint64_t image, int w, int h) override;
    void blurBehind(int eye, uint64_t image, int w, int h, const std::vector<std::array<float, 8>>& quads) override;
    void copyPanel(const Rect& rect, uint64_t image, int imageW, int imageH) override;
    void copyPanelTile(const Rect& rect, uint64_t image, int imageW, int imageH, int dx, int dy) override;
    void clearImage(uint64_t image, int imageW, int imageH) override;
    void clearImageClear(uint64_t image, int imageW, int imageH) override;
    void opaqueRect(uint64_t image, int imageW, int imageH, const Rect& r) override;
    bool framesPanes() const override { return true; }
    void copyPanelInto(const Rect& rect, uint64_t image, int imageW, int imageH, const Rect& dst) override;
    void fillRect(uint64_t image, int imageW, int imageH, const Rect& r, float red, float green, float blue, float alpha) override;
    void generateMips(uint64_t image) override;
    bool fillsWholeImage() const override;
    void paintCursor(uint64_t image, int size) override;
    void paintColor(uint64_t image, int size, uint8_t r, uint8_t g, uint8_t b) override;
    void paintPixels(uint64_t image, int w, int h, const uint8_t* rgba) override;
    double grabMs() override;
    std::string captureStats() override;

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace bvr
