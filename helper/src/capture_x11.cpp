#include "capture_x11.h"

#include <X11/Xlib.h>
#include <X11/Xutil.h>
#include <X11/extensions/XShm.h>
#include <sys/ipc.h>
#include <sys/shm.h>

#include <cstdio>
#include <cstring>
#include <strings.h>

namespace bvr {

namespace {

int g_xError = 0;
int recordXError(Display*, XErrorEvent* e) {
    g_xError = e->error_code;
    return 0;
}

// Runs X calls with errors recorded instead of fatal, since the game window can
// vanish between any two calls.
struct ErrorTrap {
    Display* dpy;
    int (*previous)(Display*, XErrorEvent*);
    explicit ErrorTrap(Display* d) : dpy(d) {
        XSync(dpy, False);
        g_xError = 0;
        previous = XSetErrorHandler(recordXError);
    }
    bool failed() {
        XSync(dpy, False);
        return g_xError != 0;
    }
    ~ErrorTrap() {
        XSync(dpy, False);
        XSetErrorHandler(previous);
    }
};

bool contains(const char* haystack, const std::string& needle) {
    return haystack && strcasestr(haystack, needle.c_str()) != nullptr;
}

struct Slot {
    XImage* image = nullptr;
    XShmSegmentInfo shm{};
    int w = 0, h = 0;
};

}  // namespace

struct X11Capture::Impl {
    Display* dpy = nullptr;
    bool useShm = false;
    Window window = 0;
    Visual* visual = nullptr;
    int depth = 0;
    int w = 0, h = 0;
    Slot slots[4];

    void freeSlot(Slot& s) {
        if (!s.image) return;
        if (useShm) {
            XShmDetach(dpy, &s.shm);
            s.image->data = nullptr;
            XDestroyImage(s.image);
            shmdt(s.shm.shmaddr);
        } else {
            XDestroyImage(s.image);
        }
        s = Slot{};
    }

    bool allocSlot(Slot& s, int width, int height) {
        freeSlot(s);
        if (!useShm) {
            s.w = width;
            s.h = height;
            return true;
        }
        s.image = XShmCreateImage(dpy, visual, unsigned(depth), ZPixmap, nullptr, &s.shm, unsigned(width), unsigned(height));
        if (!s.image) return false;
        s.shm.shmid = shmget(IPC_PRIVATE, size_t(s.image->bytes_per_line) * size_t(s.image->height), IPC_CREAT | 0600);
        if (s.shm.shmid < 0) {
            XDestroyImage(s.image);
            s = Slot{};
            return false;
        }
        s.shm.shmaddr = s.image->data = (char*)shmat(s.shm.shmid, nullptr, 0);
        s.shm.readOnly = False;
        XShmAttach(dpy, &s.shm);
        XSync(dpy, False);
        shmctl(s.shm.shmid, IPC_RMID, nullptr);  // freed once both sides detach
        s.w = width;
        s.h = height;
        return true;
    }

    void search(Window w, const std::string& match, Window& best, long& bestArea) {
        XWindowAttributes a;
        if (!XGetWindowAttributes(dpy, w, &a)) return;
        if (a.map_state == IsViewable && a.c_class == InputOutput && a.width >= 320 && a.height >= 200) {
            bool hit = false;
            XClassHint hint{};
            if (XGetClassHint(dpy, w, &hint)) {
                hit = contains(hint.res_name, match) || contains(hint.res_class, match);
                if (hint.res_name) XFree(hint.res_name);
                if (hint.res_class) XFree(hint.res_class);
            }
            if (!hit) {
                char* name = nullptr;
                if (XFetchName(dpy, w, &name) && name) {
                    hit = strcasecmp(name, match.c_str()) == 0;
                    XFree(name);
                }
            }
            long area = long(a.width) * a.height;
            if (hit && area > bestArea) {
                best = w;
                bestArea = area;
            }
        }
        Window root, parent, *children = nullptr;
        unsigned count = 0;
        if (XQueryTree(dpy, w, &root, &parent, &children, &count)) {
            for (unsigned i = 0; i < count; i++) search(children[i], match, best, bestArea);
            if (children) XFree(children);
        }
    }

    void detach() {
        for (Slot& s : slots) freeSlot(s);
        window = 0;
    }
};

X11Capture::X11Capture() : impl_(new Impl) {}

X11Capture::~X11Capture() {
    if (impl_->dpy) {
        impl_->detach();
        XCloseDisplay(impl_->dpy);
    }
}

bool X11Capture::open() {
    impl_->dpy = XOpenDisplay(nullptr);
    if (!impl_->dpy) {
        fprintf(stderr, "[helper] cannot open X display (DISPLAY=%s)\n", getenv("DISPLAY") ? getenv("DISPLAY") : "");
        return false;
    }
    impl_->useShm = XShmQueryExtension(impl_->dpy);
    return true;
}

bool X11Capture::attached() const { return impl_->window != 0; }
uintptr_t X11Capture::window() const { return impl_->window; }
int X11Capture::width() const { return impl_->w; }
int X11Capture::height() const { return impl_->h; }

bool X11Capture::attach(const std::string& match) {
    Impl& m = *impl_;
    if (!m.dpy) return false;
    ErrorTrap trap(m.dpy);

    if (m.window) {
        XWindowAttributes a;
        if (XGetWindowAttributes(m.dpy, m.window, &a) && !trap.failed() && a.map_state == IsViewable) {
            if (a.width != m.w || a.height != m.h || a.depth != m.depth) {
                for (Slot& s : m.slots) m.freeSlot(s);
                m.w = a.width;
                m.h = a.height;
                m.depth = a.depth;
                m.visual = a.visual;
            }
            return true;
        }
        fprintf(stderr, "[helper] game window gone\n");
        m.detach();
    }

    Window best = 0;
    long bestArea = 0;
    m.search(DefaultRootWindow(m.dpy), match, best, bestArea);
    if (!best) return false;
    XWindowAttributes a;
    if (!XGetWindowAttributes(m.dpy, best, &a) || trap.failed()) return false;
    m.window = best;
    m.w = a.width;
    m.h = a.height;
    m.depth = a.depth;
    m.visual = a.visual;
    fprintf(stderr, "[helper] found game window 0x%lx, %dx%d, depth %d, %s\n", best, m.w, m.h, m.depth,
            m.useShm ? "XShm" : "XGetImage");
    return true;
}

const uint8_t* X11Capture::grab(int slot, const Rect& r, int& stride) {
    Impl& m = *impl_;
    if (!m.window || slot < 0 || slot >= 4 || r.empty() || r.x < 0 || r.y < 0 || r.right() > m.w || r.bottom() > m.h)
        return nullptr;
    Slot& s = m.slots[slot];
    if ((s.w != r.w || s.h != r.h) && !m.allocSlot(s, r.w, r.h)) return nullptr;

    ErrorTrap trap(m.dpy);
    bool ok;
    if (m.useShm) {
        ok = XShmGetImage(m.dpy, m.window, s.image, r.x, r.y, AllPlanes);
    } else {
        if (s.image) XDestroyImage(s.image);
        s.image = XGetImage(m.dpy, m.window, r.x, r.y, unsigned(r.w), unsigned(r.h), AllPlanes, ZPixmap);
        ok = s.image != nullptr;
    }
    if (!ok || trap.failed() || s.image->bits_per_pixel != 32) return nullptr;
    stride = s.image->bytes_per_line;
    return (const uint8_t*)s.image->data;
}

}  // namespace bvr
