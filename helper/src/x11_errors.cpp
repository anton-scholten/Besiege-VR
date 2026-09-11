#include "x11_errors.h"

namespace bvr {

namespace {

// Xlib calls the handler on the thread whose request failed, while it waits for the
// reply, so a thread-local is exactly "the last error from this thread's calls".
thread_local int t_lastError = 0;

int recordError(Display*, XErrorEvent* e) {
    t_lastError = e->error_code;
    return 0;
}

}  // namespace

void installXErrorHandler() { XSetErrorHandler(recordError); }

XErrorScope::XErrorScope(Display* dpy) : dpy_(dpy) {
    XSync(dpy_, False);
    t_lastError = 0;
}

bool XErrorScope::failed() {
    XSync(dpy_, False);
    return t_lastError != 0;
}

}  // namespace bvr
