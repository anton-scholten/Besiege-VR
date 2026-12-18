// The OpenGL calls past 1.1 on Windows (gl_api.h).
#ifdef _WIN32
#include "gl_api.h"

#include <cstdint>
#include <cstdio>

// At global scope: each name is the macro for bvr::gl::<name>.
#define BVR_GL_DEFINE(name, type) type name = nullptr;
BVR_GL_FUNCTIONS(BVR_GL_DEFINE)
#undef BVR_GL_DEFINE

bool bvr::gl::load() {
    bool ok = true;
    // wglGetProcAddress answers with small numbers instead of null on some drivers.
#define BVR_GL_LOAD(name, type)                                                     \
    {                                                                               \
        PROC p = wglGetProcAddress(#name);                                          \
        intptr_t v = intptr_t(p);                                                   \
        name = (v == 0 || v == 1 || v == 2 || v == 3 || v == -1) ? nullptr : (type)(void*)p; \
        if (!name) {                                                                \
            fprintf(stderr, "[vr] OpenGL call %s missing\n", #name);                \
            ok = false;                                                             \
        }                                                                           \
    }
    BVR_GL_FUNCTIONS(BVR_GL_LOAD)
#undef BVR_GL_LOAD
    return ok;
}
#endif
