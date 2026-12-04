#include "backend_d3d11_win.h"

#include "stamp.h"

#define WIN32_LEAN_AND_MEAN
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <d3d11.h>
#include <dxgi1_2.h>

#define XR_USE_PLATFORM_WIN32
#define XR_USE_GRAPHICS_API_D3D11
#include <openxr/openxr_platform.h>

#include <chrono>
#include <cstdio>
#include <cstring>
#include <cwchar>
#include <string>
#include <vector>

namespace bvr {

namespace {

// Same typeless family as the desktop's B8G8R8A8_UNORM, so CopySubresourceRegion
// moves the bytes unchanged -- and the game's pixels are already sRGB-encoded.
constexpr int64_t kBgraSrgb = DXGI_FORMAT_B8G8R8A8_UNORM_SRGB;
constexpr int64_t kBgra = DXGI_FORMAT_B8G8R8A8_UNORM;

using Clock = std::chrono::steady_clock;

double msSince(Clock::time_point t) {
    return std::chrono::duration<double, std::milli>(Clock::now() - t).count();
}

double secondsSince(Clock::time_point t) {
    return std::chrono::duration<double>(Clock::now() - t).count();
}

template <typename T>
void release(T*& p) {
    if (p) p->Release();
    p = nullptr;
}

struct WindowSearch {
    std::wstring title;
    HWND best = nullptr;
    long bestArea = 0;
};

BOOL CALLBACK visitWindow(HWND hwnd, LPARAM data) {
    WindowSearch* search = (WindowSearch*)data;
    if (!IsWindowVisible(hwnd)) return TRUE;
    wchar_t title[256];
    if (GetWindowTextW(hwnd, title, 256) <= 0 || _wcsicmp(title, search->title.c_str()) != 0) return TRUE;
    RECT r;
    if (!GetClientRect(hwnd, &r)) return TRUE;
    long area = long(r.right - r.left) * long(r.bottom - r.top);
    if (area > search->bestArea) {
        search->best = hwnd;
        search->bestArea = area;
    }
    return TRUE;
}

}  // namespace

struct D3D11Backend::Impl {
    IDXGIAdapter1* adapter = nullptr;
    ID3D11Device* device = nullptr;
    ID3D11DeviceContext* context = nullptr;
    XrGraphicsBindingD3D11KHR bindingInfo{XR_TYPE_GRAPHICS_BINDING_D3D11_KHR};

    HttpServer* http = nullptr;
    std::wstring title;
    HWND hwnd = nullptr;
    HMONITOR monitor = nullptr;
    POINT offset{0, 0};  // window client origin within the duplicated output
    Clock::time_point lastFind = Clock::now() - std::chrono::seconds(10);
    bool warnedAdapter = false;

    IDXGIOutputDuplication* duplication = nullptr;
    ID3D11Texture2D* desktop = nullptr;    // copy of the newest desktop frame
    ID3D11Texture2D* stampCopy = nullptr;  // CPU-readable stamp row
    int stampW = 0, stampH = 0;
    uint64_t frameSerial = 0, panelSerial = 0;
    uint32_t lastId = 0;
    Layout layout;
    Clock::time_point lastPanel = Clock::now();
    double grabTotal = 0;
    int grabCount = 0;

    ~Impl() {
        release(stampCopy);
        release(desktop);
        release(duplication);
        release(context);
        release(device);
        release(adapter);
    }

    void findWindow() {
        if (secondsSince(lastFind) < 1.0 && hwnd && IsWindow(hwnd)) return;
        lastFind = Clock::now();
        WindowSearch search;
        search.title = title;
        EnumWindows(visitWindow, LPARAM(&search));
        if (search.best != hwnd) {
            hwnd = search.best;
            if (hwnd) fprintf(stderr, "[helper] found game window\n");
        }
        if (!hwnd) return;

        HMONITOR m = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (m != monitor || !duplication) duplicate(m);
        POINT origin{0, 0};
        ClientToScreen(hwnd, &origin);
        MONITORINFO info{};
        info.cbSize = sizeof info;
        if (GetMonitorInfoW(monitor, &info)) {
            offset.x = origin.x - info.rcMonitor.left;
            offset.y = origin.y - info.rcMonitor.top;
        }
    }

    // Duplication only works for an output of the adapter the device is on, which
    // is the adapter the runtime chose.
    void duplicate(HMONITOR m) {
        release(duplication);
        release(desktop);
        monitor = m;
        IDXGIOutput* output = nullptr;
        for (UINT i = 0; adapter->EnumOutputs(i, &output) != DXGI_ERROR_NOT_FOUND; i++) {
            DXGI_OUTPUT_DESC desc;
            bool match = SUCCEEDED(output->GetDesc(&desc)) && desc.Monitor == m;
            if (match) {
                IDXGIOutput1* output1 = nullptr;
                if (SUCCEEDED(output->QueryInterface(__uuidof(IDXGIOutput1), (void**)&output1))) {
                    HRESULT hr = output1->DuplicateOutput(device, &duplication);
                    if (FAILED(hr)) fprintf(stderr, "[helper] desktop duplication failed (0x%08lx)\n", (unsigned long)hr);
                    release(output1);
                }
            }
            release(output);
            if (match) break;
        }
        if (!duplication && !warnedAdapter) {
            fprintf(stderr, "[helper] cannot capture the monitor Besiege is on; it must be driven by the GPU the "
                            "headset uses\n");
            warnedAdapter = true;
        }
    }

    // True when a new desktop image has been copied into `desktop`.
    bool grabFrame() {
        if (!duplication) return false;
        DXGI_OUTDUPL_FRAME_INFO info;
        IDXGIResource* resource = nullptr;
        HRESULT hr = duplication->AcquireNextFrame(0, &info, &resource);
        if (hr == DXGI_ERROR_WAIT_TIMEOUT) return false;
        if (hr == DXGI_ERROR_ACCESS_LOST) {  // mode change, fullscreen switch, secure desktop
            release(duplication);
            return false;
        }
        if (FAILED(hr)) return false;

        bool updated = info.LastPresentTime.QuadPart != 0;  // zero: only the mouse moved
        ID3D11Texture2D* frame = nullptr;
        if (updated && SUCCEEDED(resource->QueryInterface(__uuidof(ID3D11Texture2D), (void**)&frame))) {
            D3D11_TEXTURE2D_DESC desc;
            frame->GetDesc(&desc);
            D3D11_TEXTURE2D_DESC have{};
            if (desktop) desktop->GetDesc(&have);
            if (!desktop || have.Width != desc.Width || have.Height != desc.Height) {
                release(desktop);
                desc.Usage = D3D11_USAGE_DEFAULT;
                desc.BindFlags = 0;
                desc.CPUAccessFlags = 0;
                desc.MiscFlags = 0;
                device->CreateTexture2D(&desc, nullptr, &desktop);
            }
            if (desktop) context->CopyResource(desktop, frame);
            release(frame);
        }
        release(resource);
        duplication->ReleaseFrame();
        return updated && desktop;
    }

    // Window rect -> source box in the desktop texture, or false if it is off it.
    bool box(const Rect& r, D3D11_BOX& b) {
        if (!desktop) return false;
        D3D11_TEXTURE2D_DESC desc;
        desktop->GetDesc(&desc);
        long left = offset.x + r.x, top = offset.y + r.y;
        if (left < 0 || top < 0 || left + r.w > long(desc.Width) || top + r.h > long(desc.Height)) return false;
        b = D3D11_BOX{UINT(left), UINT(top), 0, UINT(left + r.w), UINT(top + r.h), 1};
        return true;
    }

    bool readStamp(const Layout& l, uint32_t& id) {
        Rect r = l.stamp();
        D3D11_BOX b;
        if (!box(r, b)) return false;
        if (!stampCopy || stampW != r.w || stampH != r.h) {
            release(stampCopy);
            D3D11_TEXTURE2D_DESC desc{};
            desc.Width = UINT(r.w);
            desc.Height = UINT(r.h);
            desc.MipLevels = desc.ArraySize = 1;
            desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
            desc.SampleDesc.Count = 1;
            desc.Usage = D3D11_USAGE_STAGING;
            desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
            if (FAILED(device->CreateTexture2D(&desc, nullptr, &stampCopy))) return false;
            stampW = r.w;
            stampH = r.h;
        }
        context->CopySubresourceRegion(stampCopy, 0, 0, 0, 0, desktop, 0, &b);
        D3D11_MAPPED_SUBRESOURCE mapped;
        if (FAILED(context->Map(stampCopy, 0, D3D11_MAP_READ, 0, &mapped))) return false;
        bool ok = decodeStamp((const uint8_t*)mapped.pData, r.w, r.h, int(mapped.RowPitch), r.x, r.y, l, id);
        context->Unmap(stampCopy, 0);
        return ok;
    }

    void copy(const Rect& r, uint64_t image) {
        D3D11_BOX b;
        if (!box(r, b)) return;
        context->CopySubresourceRegion((ID3D11Texture2D*)(uintptr_t)image, 0, 0, 0, 0, desktop, 0, &b);
    }

    // The same, into the image at (dx, dy): a group's buttons composed into one texture.
    void copyTo(const Rect& r, uint64_t image, int dx, int dy) {
        D3D11_BOX b;
        if (!box(r, b)) return;
        context->CopySubresourceRegion((ID3D11Texture2D*)(uintptr_t)image, 0, UINT(dx), UINT(dy), 0, desktop, 0, &b);
    }
};

D3D11Backend::D3D11Backend() : impl_(new Impl) {
    SetProcessDPIAware();  // window and monitor rectangles in real pixels
}

D3D11Backend::~D3D11Backend() = default;

const char* D3D11Backend::extension() const { return XR_KHR_D3D11_ENABLE_EXTENSION_NAME; }

bool D3D11Backend::createDevice(XrInstance instance, XrSystemId system) {
    Impl& m = *impl_;
    XrGraphicsRequirementsD3D11KHR req{XR_TYPE_GRAPHICS_REQUIREMENTS_D3D11_KHR};
    PFN_xrVoidFunction fn = nullptr;
    if (XR_FAILED(xrGetInstanceProcAddr(instance, "xrGetD3D11GraphicsRequirementsKHR", &fn)) || !fn ||
        XR_FAILED(((PFN_xrGetD3D11GraphicsRequirementsKHR)fn)(instance, system, &req))) {
        fprintf(stderr, "[helper] runtime gave no Direct3D 11 requirements\n");
        return false;
    }

    IDXGIFactory1* factory = nullptr;
    if (FAILED(CreateDXGIFactory1(__uuidof(IDXGIFactory1), (void**)&factory))) return false;
    for (UINT i = 0; factory->EnumAdapters1(i, &m.adapter) != DXGI_ERROR_NOT_FOUND; i++) {
        DXGI_ADAPTER_DESC1 desc;
        if (SUCCEEDED(m.adapter->GetDesc1(&desc)) && memcmp(&desc.AdapterLuid, &req.adapterLuid, sizeof(LUID)) == 0) {
            fprintf(stderr, "[helper] Direct3D 11 on %ls\n", desc.Description);
            break;
        }
        release(m.adapter);
    }
    release(factory);
    if (!m.adapter) {
        fprintf(stderr, "[helper] the GPU the runtime asked for was not found\n");
        return false;
    }

    D3D_FEATURE_LEVEL levels[] = {D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL_11_0};
    UINT count = req.minFeatureLevel > D3D_FEATURE_LEVEL_11_0 ? 1 : 2;
    HRESULT hr = D3D11CreateDevice(m.adapter, D3D_DRIVER_TYPE_UNKNOWN, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT, levels,
                                   count, D3D11_SDK_VERSION, &m.device, nullptr, &m.context);
    if (FAILED(hr)) {
        fprintf(stderr, "[helper] cannot create a Direct3D 11 device (0x%08lx)\n", (unsigned long)hr);
        return false;
    }
    m.bindingInfo.device = m.device;
    return true;
}

const XrBaseInStructure* D3D11Backend::binding() const {
    return (const XrBaseInStructure*)&impl_->bindingInfo;
}

std::vector<int64_t> D3D11Backend::formats() const { return {kBgraSrgb, kBgra}; }

bool D3D11Backend::images(XrSwapchain swapchain, std::vector<uint64_t>& out) {
    uint32_t count = 0;
    if (XR_FAILED(xrEnumerateSwapchainImages(swapchain, 0, &count, nullptr))) return false;
    std::vector<XrSwapchainImageD3D11KHR> images(count, XrSwapchainImageD3D11KHR{XR_TYPE_SWAPCHAIN_IMAGE_D3D11_KHR});
    if (XR_FAILED(xrEnumerateSwapchainImages(swapchain, count, &count, (XrSwapchainImageBaseHeader*)images.data())))
        return false;
    out.clear();
    for (const auto& image : images) out.push_back(uint64_t(uintptr_t(image.texture)));
    return true;
}

void D3D11Backend::startCapture(HttpServer& http, const std::string& windowMatch, bool) {
    impl_->http = &http;
    // The window is matched by title: Unity's is exactly the product name.
    std::wstring title(windowMatch.begin(), windowMatch.end());
    impl_->title = title;
}

void D3D11Backend::stopCapture() { impl_->http = nullptr; }

uintptr_t D3D11Backend::window() const { return uintptr_t(impl_->hwnd); }

bool D3D11Backend::takeEyes(uint32_t& id, Layout& layout) {
    Impl& m = *impl_;
    if (!m.http) return false;
    m.findWindow();
    Layout l = m.http->layout();
    if (!m.hwnd || !l.valid()) return false;

    auto t0 = Clock::now();
    if (!m.grabFrame()) return false;
    m.frameSerial++;
    m.layout = l;
    uint32_t stamp = 0;
    if (!m.readStamp(l, stamp) || stamp == m.lastId) return false;
    m.lastId = stamp;
    m.grabTotal += msSince(t0);
    m.grabCount++;
    id = stamp;
    layout = l;
    return true;
}

bool D3D11Backend::takePanel(Layout& layout) {
    Impl& m = *impl_;
    // From the frame takeEyes just grabbed, at about 30 Hz.
    if (m.frameSerial == m.panelSerial || m.layout.panel.empty() || secondsSince(m.lastPanel) < 0.033) return false;
    m.panelSerial = m.frameSerial;
    m.lastPanel = Clock::now();
    layout = m.layout;
    return true;
}

void D3D11Backend::copyEyes(const Rect& rect, uint64_t image) { impl_->copy(rect, image); }

// 1:1 into the top-left corner; D3D's image origin is top-left, so imageRect says it plainly.
void D3D11Backend::copyPanel(const Rect& rect, uint64_t image, int, int) { impl_->copy(rect, image); }

void D3D11Backend::copyPanelTile(const Rect& rect, uint64_t image, int, int, int dx, int dy) {
    impl_->copyTo(rect, image, dx, dy);
}

void D3D11Backend::clearImage(uint64_t image, int imageW, int imageH) {
    std::vector<uint8_t> pixels(size_t(imageW) * size_t(imageH) * 4, 0);
    for (size_t i = 3; i < pixels.size(); i += 4) pixels[i] = 255;
    impl_->context->UpdateSubresource((ID3D11Texture2D*)(uintptr_t)image, 0, nullptr, pixels.data(), UINT(imageW * 4), 0);
}

bool D3D11Backend::fillsWholeImage() const { return false; }

void D3D11Backend::paintCursor(uint64_t image, int size) {
    // A dark ring with a bright centre, BGRA.
    std::vector<uint8_t> pixels(size_t(size) * size_t(size) * 4);
    for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++) {
            bool centre = x >= 4 && y >= 4 && x < size - 4 && y < size - 4;
            uint8_t v = centre ? 255 : 13;
            uint8_t* p = &pixels[size_t(y * size + x) * 4];
            p[0] = p[1] = p[2] = v;
            p[3] = 255;
        }
    impl_->context->UpdateSubresource((ID3D11Texture2D*)(uintptr_t)image, 0, nullptr, pixels.data(), UINT(size * 4), 0);
}

void D3D11Backend::paintColor(uint64_t image, int size, uint8_t r, uint8_t g, uint8_t b) {
    std::vector<uint8_t> pixels(size_t(size) * size_t(size) * 4);
    for (size_t i = 0; i < pixels.size(); i += 4) {
        pixels[i] = b;  // BGRA
        pixels[i + 1] = g;
        pixels[i + 2] = r;
        pixels[i + 3] = 255;
    }
    impl_->context->UpdateSubresource((ID3D11Texture2D*)(uintptr_t)image, 0, nullptr, pixels.data(), UINT(size * 4), 0);
}

void D3D11Backend::paintPixels(uint64_t image, int w, int h, const uint8_t* rgba) {
    std::vector<uint8_t> pixels(size_t(w) * size_t(h) * 4);
    for (size_t i = 0; i < pixels.size(); i += 4) {
        pixels[i] = rgba[i + 2];  // BGRA
        pixels[i + 1] = rgba[i + 1];
        pixels[i + 2] = rgba[i];
        pixels[i + 3] = rgba[i + 3];
    }
    impl_->context->UpdateSubresource((ID3D11Texture2D*)(uintptr_t)image, 0, nullptr, pixels.data(), UINT(w * 4), 0);
}

double D3D11Backend::grabMs() {
    double mean = impl_->grabCount ? impl_->grabTotal / impl_->grabCount : 0.0;
    impl_->grabTotal = 0;
    impl_->grabCount = 0;
    return mean;
}

}  // namespace bvr
