#include "x11_errors.h"

namespace bvr {

namespace {

// Xlib calls the handler on the thread whose request failed, while it waits for the
// reply, so a thread-local is exactly "the last error from this thread's calls".
thread_local int t_lastError = 0;
thread_local bool t_ours = false;
XErrorHandler g_previous = nullptr;
bool g_installed = false;

int recordError(Display* dpy, XErrorEvent* e) {
    if (t_ours || !g_previous) {
        t_lastError = e->error_code;
        return 0;
    }
    return g_previous(dpy, e);
}

}  // namespace

void installXErrorHandler() {
    if (g_installed) return;
    g_installed = true;
    g_previous = XSetErrorHandler(recordError);
}

void markXThreadOurs() { t_ours = true; }

XErrorScope::XErrorScope(Display* dpy) : dpy_(dpy) {
    XSync(dpy_, False);
    t_lastError = 0;
}

bool XErrorScope::failed() {
    XSync(dpy_, False);
    return t_lastError != 0;
}

}  // namespace bvr
