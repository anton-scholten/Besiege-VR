// What differs between platforms: the graphics API the runtime is given, and how
// the game window is captured and copied into swapchain images. xr_core.cpp is
// everything else, and drives one of these.
#pragma once

#include "common.h"
#include "http_server.h"

#include <openxr/openxr.h>

#include <cstdint>
#include <string>
#include <vector>

namespace bvr {

class Backend {
public:
    virtual ~Backend() = default;

    // The XR_KHR_*_enable extension this backend needs.
    virtual const char* extension() const = 0;

    // After xrGetSystem: make a device the runtime can use.
    virtual bool createDevice(XrInstance instance, XrSystemId system) = 0;

    // The XrGraphicsBinding* to chain into XrSessionCreateInfo.
    virtual const XrBaseInStructure* binding() const = 0;

    // Swapchain formats this backend can copy captured pixels into unchanged, best first.
    virtual std::vector<int64_t> formats() const = 0;

    // A swapchain's images as backend handles (GL texture names, ID3D11Texture2D pointers).
    virtual bool images(XrSwapchain swapchain, std::vector<uint64_t>& out) = 0;

    // `menus` false: capture the eyes only.
    virtual void startCapture(HttpServer& http, const std::string& windowMatch, bool menus = true) = 0;
    virtual void stopCapture() = 0;

    // The game window's native handle, for input; 0 when not found.
    virtual uintptr_t window() const = 0;

    // The newest captured eyes, once: the pose id stamped on them and the layout they
    // were drawn with. Everything copyEyes needs is ready when this returns true.
    virtual bool takeEyes(uint32_t& id, Layout& layout) = 0;

    // The newest captured panel, once, with the layout (and menus) it was drawn with.
    virtual bool takePanel(Layout& layout) = 0;

    // Copy a window rectangle of the last taken eyes into a swapchain image of its size,
    // the right way up for the API.
    virtual void copyEyes(const Rect& rect, uint64_t image) = 0;

    // Copy a window rectangle of the last taken panel into a swapchain image of
    // imageW x imageH, which may be larger: see fillsWholeImage.
    virtual void copyPanel(const Rect& rect, uint64_t image, int imageW, int imageH) = 0;

    // Fill the smaller mip levels of a swapchain image from its first, after a copy. Menus
    // are drawn at full window size and shown far smaller: without mips their text shimmers
    // as the head moves. A backend may leave this out (one level is then sampled).
    virtual void generateMips(uint64_t /*image*/) {}

    // True: copyPanel stretches the rectangle over the whole image. False: it copies it
    // 1:1 into the image's top-left corner. Decides the imageRect the layer uses.
    virtual bool fillsWholeImage() const = 0;

    // Fill a square swapchain image with the controller cursor.
    virtual void paintCursor(uint64_t image, int size) = 0;
    // A size x size swapchain image filled with one opaque colour (the hands' rays).
    virtual void paintColor(uint64_t image, int size, uint8_t r, uint8_t g, uint8_t b) = 0;

    // Mean milliseconds per eye capture since the last call.
    virtual double grabMs() = 0;
    // Capture counts since the last call, for the 5 s report (empty if the backend has none):
    // eye frames captured, captured but replaced before the frame loop took them, menu grab ms.
    virtual std::string captureStats() { return ""; }
};

}  // namespace bvr
