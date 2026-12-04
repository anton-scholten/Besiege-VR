// X errors that do not kill the game. The X calls made by Besiege VR's own threads can fail
// (the window went away, a drawable is not what it seemed), and Xlib's default handler exits
// the process on any error. The handler records errors raised by our threads for the thread
// whose call caused them and passes every other error on to the handler that was there
// before, so Unity's own X errors are handled as they always were.
#pragma once

#include <X11/Xlib.h>

namespace bvr {

// Once, on any thread, before any thread of ours makes X calls.
void installXErrorHandler();

// Call first thing on each thread of ours that makes X calls.
void markXThreadOurs();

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
