#include "input_x11.h"

#include <X11/Xlib.h>

#include <cstdio>

// XTest's own header comes with libxtst-dev; the calls used here are stable since
// X11R6, so declare them and link libXtst.so.6 directly.
extern "C" {
Bool XTestQueryExtension(Display*, int*, int*, int*, int*);
int XTestFakeMotionEvent(Display*, int, int, int, unsigned long);
int XTestFakeButtonEvent(Display*, unsigned int, Bool, unsigned long);
int XTestFakeKeyEvent(Display*, unsigned int, Bool, unsigned long);
}

namespace bvr {

struct X11Input::Impl {
    Display* dpy = nullptr;
    int gameW = 0, gameH = 0;  // the game's pixels (0: same as the window's)

    // The window's size, or false when it is the game's (nothing to scale).
    bool windowSize(Window w, int& ww, int& wh) {
        if (gameW <= 0 || gameH <= 0) return false;
        XWindowAttributes a;
        if (!XGetWindowAttributes(dpy, w, &a) || a.width <= 0 || a.height <= 0) return false;
        ww = a.width;
        wh = a.height;
        return ww != gameW || wh != gameH;
    }
};

X11Input::X11Input() : impl_(new Impl) {}

X11Input::~X11Input() {
    if (impl_->dpy) XCloseDisplay(impl_->dpy);
}

bool X11Input::open() {
    impl_->dpy = XOpenDisplay(nullptr);
    int event, error, major, minor;
    if (!impl_->dpy || !XTestQueryExtension(impl_->dpy, &event, &error, &major, &minor)) {
        fprintf(stderr, "[vr] XTest unavailable: controllers cannot drive the mouse\n");
        return false;
    }
    return true;
}

void X11Input::moveTo(uintptr_t window, int x, int y) {
    Display* d = impl_->dpy;
    if (!d || !window) return;
    int ww, wh;
    if (impl_->windowSize(Window(window), ww, wh)) {
        // The middle of the game's pixel in the window's; pointer() maps it back to the same one.
        x = int((x + 0.5) * ww / impl_->gameW);
        y = int((y + 0.5) * wh / impl_->gameH);
    }
    int rootX = 0, rootY = 0;
    Window child;
    if (!XTranslateCoordinates(d, Window(window), DefaultRootWindow(d), x, y, &rootX, &rootY, &child)) return;
    XTestFakeMotionEvent(d, -1, rootX, rootY, 0);
    XFlush(d);
}

void X11Input::button(int button, bool down) {
    if (!impl_->dpy) return;
    XTestFakeButtonEvent(impl_->dpy, unsigned(button), down, 0);
    XFlush(impl_->dpy);
}

void X11Input::key(const std::string& name, bool down) {
    Display* d = impl_->dpy;
    if (!d) return;
    KeySym sym = XStringToKeysym(name.c_str());
    if (sym == NoSymbol) return;
    KeyCode code = XKeysymToKeycode(d, sym);
    if (!code) return;
    XTestFakeKeyEvent(d, code, down, 0);
    XFlush(d);
}

bool X11Input::pointer(uintptr_t window, int& x, int& y) {
    Display* d = impl_->dpy;
    if (!d || !window) return false;
    Window root, child;
    int rootX, rootY;
    unsigned int mask;
    if (!XQueryPointer(d, Window(window), &root, &child, &rootX, &rootY, &x, &y, &mask)) return false;
    int ww, wh;
    if (impl_->windowSize(Window(window), ww, wh)) {
        x = int((x + 0.5) * impl_->gameW / ww);
        y = int((y + 0.5) * impl_->gameH / wh);
    }
    return true;
}

void X11Input::gameSize(int w, int h) {
    impl_->gameW = w;
    impl_->gameH = h;
}

void X11Input::wheel(int steps) {
    int b = steps > 0 ? 4 : 5;
    for (int i = 0; i < (steps > 0 ? steps : -steps); i++) {
        button(b, true);
        button(b, false);
    }
}

}  // namespace bvr
