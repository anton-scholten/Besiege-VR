// X errors that do not kill the helper. The game window can vanish between any two
// Xlib calls (Besiege closed, restarted, went fullscreen), and Xlib's default handler
// exits the process on the resulting BadWindow. One handler for the whole process,
// installed at startup, records the error for the thread whose call caused it.
#pragma once

#include <X11/Xlib.h>

namespace bvr {

void installXErrorHandler();

// Runs X calls on one display with errors recorded rather than fatal:
//   XErrorScope scope(dpy); ... calls ...; if (scope.failed()) ...
class XErrorScope {
public:
    explicit XErrorScope(Display* dpy);
    bool failed();  // syncs first, so every error from calls above has arrived

private:
    Display* dpy_;
};

}  // namespace bvr
