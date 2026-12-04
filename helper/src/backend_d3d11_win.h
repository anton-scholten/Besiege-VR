// Windows: Direct3D 11 for the runtime, DXGI Desktop Duplication for the window.
// Captured frames stay on the GPU: the stamp row is the only thing read back.
#pragma once

#include "backend.h"

#include <memory>

namespace bvr {

class D3D11Backend : public Backend {
public:
    D3D11Backend();
    ~D3D11Backend() override;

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
    bool fillsWholeImage() const override;
    void paintCursor(uint64_t image, int size) override;
    void paintColor(uint64_t image, int size, uint8_t r, uint8_t g, uint8_t b) override;
    void paintPixels(uint64_t image, int w, int h, const uint8_t* rgba) override;
    double grabMs() override;

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace bvr
