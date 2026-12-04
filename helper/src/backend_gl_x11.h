// Linux: OpenGL (GLX) for the runtime, XShm for the window. A capture thread
// polls the window; takeEyes uploads through a pixel buffer object.
#pragma once

#include "backend.h"
#include "capture_x11.h"

#include <memory>

namespace bvr {

class GlX11Backend : public Backend {
public:
    GlX11Backend();
    ~GlX11Backend() override;

    const char* extension() const override;
    bool createDevice(XrInstance instance, XrSystemId system) override;
    const XrBaseInStructure* binding() const override;
    std::vector<int64_t> formats() const override;
    bool images(XrSwapchain swapchain, std::vector<uint64_t>& out) override;
    void startCapture(HttpServer& http, const std::string& windowMatch, bool menus = true) override;
    void stopCapture() override;
    uintptr_t window() const override;
    bool takeEyes(uint32_t& id, Layout& layout) override;
    bool takePanel(Layout& layout) override;
    void copyEyes(const Rect& rect, uint64_t image) override;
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
