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

    virtual void startCapture(HttpServer& http, const std::string& windowMatch) = 0;
    virtual void stopCapture() = 0;

    // The game window's native handle, for input; 0 when not found.
    virtual uintptr_t window() const = 0;

    // The newest captured eyes, once: the pose id stamped on them and the layout they
    // were drawn with. Everything copyEyes needs is ready when this returns true.
    virtual bool takeEyes(uint32_t& id, Layout& layout) = 0;
    virtual bool takePanel(Rect& rect) = 0;

    // Copy a window rectangle of the last taken capture into a swapchain image of
    // that size, the right way up for the API.
    virtual void copyEyes(const Rect& rect, uint64_t image) = 0;
    virtual void copyPanel(const Rect& rect, uint64_t image) = 0;

    // Fill a square swapchain image with the controller cursor.
    virtual void paintCursor(uint64_t image, int size) = 0;

    // Mean milliseconds per eye capture since the last call.
    virtual double grabMs() = 0;
};

}  // namespace bvr
