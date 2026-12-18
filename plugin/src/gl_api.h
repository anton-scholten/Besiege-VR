// OpenGL for the backend. On Linux the system's headers declare everything and libGL exports it.
// On Windows opengl32.dll exports only OpenGL 1.1: every later call is a pointer, loaded with
// wglGetProcAddress once a context is current (glLoad), and named as the call through a macro,
// so the backend's code is the same on both.
#pragma once

#ifdef _WIN32

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#include <GL/gl.h>
#include <GL/glext.h>

// name, PFN type
#define BVR_GL_FUNCTIONS(X)                                                    \
    X(glActiveTexture, PFNGLACTIVETEXTUREPROC)                                 \
    X(glAttachShader, PFNGLATTACHSHADERPROC)                                   \
    X(glBindBuffer, PFNGLBINDBUFFERPROC)                                       \
    X(glBindFragDataLocation, PFNGLBINDFRAGDATALOCATIONPROC)                   \
    X(glBindFramebuffer, PFNGLBINDFRAMEBUFFERPROC)                             \
    X(glBlitFramebuffer, PFNGLBLITFRAMEBUFFERPROC)                             \
    X(glBufferStorage, PFNGLBUFFERSTORAGEPROC)                                 \
    X(glClientWaitSync, PFNGLCLIENTWAITSYNCPROC)                               \
    X(glCompileShader, PFNGLCOMPILESHADERPROC)                                 \
    X(glCreateProgram, PFNGLCREATEPROGRAMPROC)                                 \
    X(glCreateShader, PFNGLCREATESHADERPROC)                                   \
    X(glDeleteBuffers, PFNGLDELETEBUFFERSPROC)                                 \
    X(glDeleteFramebuffers, PFNGLDELETEFRAMEBUFFERSPROC)                       \
    X(glDeleteProgram, PFNGLDELETEPROGRAMPROC)                                 \
    X(glDeleteShader, PFNGLDELETESHADERPROC)                                   \
    X(glDeleteSync, PFNGLDELETESYNCPROC)                                       \
    X(glFenceSync, PFNGLFENCESYNCPROC)                                         \
    X(glFramebufferTexture2D, PFNGLFRAMEBUFFERTEXTURE2DPROC)                   \
    X(glGenBuffers, PFNGLGENBUFFERSPROC)                                       \
    X(glGenerateMipmap, PFNGLGENERATEMIPMAPPROC)                               \
    X(glGenFramebuffers, PFNGLGENFRAMEBUFFERSPROC)                             \
    X(glGetProgramiv, PFNGLGETPROGRAMIVPROC)                                   \
    X(glGetShaderInfoLog, PFNGLGETSHADERINFOLOGPROC)                           \
    X(glGetShaderiv, PFNGLGETSHADERIVPROC)                                     \
    X(glGetUniformLocation, PFNGLGETUNIFORMLOCATIONPROC)                       \
    X(glLinkProgram, PFNGLLINKPROGRAMPROC)                                     \
    X(glMapBufferRange, PFNGLMAPBUFFERRANGEPROC)                               \
    X(glShaderSource, PFNGLSHADERSOURCEPROC)                                   \
    X(glUniform1f, PFNGLUNIFORM1FPROC)                                         \
    X(glUniform1i, PFNGLUNIFORM1IPROC)                                         \
    X(glUniform2f, PFNGLUNIFORM2FPROC)                                         \
    X(glUniform2fv, PFNGLUNIFORM2FVPROC)                                       \
    X(glUniform2i, PFNGLUNIFORM2IPROC)                                         \
    X(glUniform4i, PFNGLUNIFORM4IPROC)                                         \
    X(glUnmapBuffer, PFNGLUNMAPBUFFERPROC)                                     \
    X(glUseProgram, PFNGLUSEPROGRAMPROC)                                       \
    X(glWaitSync, PFNGLWAITSYNCPROC)

namespace bvr {
namespace gl {
#define BVR_GL_DECLARE(name, type) extern type name;
BVR_GL_FUNCTIONS(BVR_GL_DECLARE)
#undef BVR_GL_DECLARE
// Loads them all with the current context; false (and logs) if any is missing.
bool load();
}  // namespace gl
}  // namespace bvr

#define glActiveTexture bvr::gl::glActiveTexture
#define glAttachShader bvr::gl::glAttachShader
#define glBindBuffer bvr::gl::glBindBuffer
#define glBindFragDataLocation bvr::gl::glBindFragDataLocation
#define glBindFramebuffer bvr::gl::glBindFramebuffer
#define glBlitFramebuffer bvr::gl::glBlitFramebuffer
#define glBufferStorage bvr::gl::glBufferStorage
#define glClientWaitSync bvr::gl::glClientWaitSync
#define glCompileShader bvr::gl::glCompileShader
#define glCreateProgram bvr::gl::glCreateProgram
#define glCreateShader bvr::gl::glCreateShader
#define glDeleteBuffers bvr::gl::glDeleteBuffers
#define glDeleteFramebuffers bvr::gl::glDeleteFramebuffers
#define glDeleteProgram bvr::gl::glDeleteProgram
#define glDeleteShader bvr::gl::glDeleteShader
#define glDeleteSync bvr::gl::glDeleteSync
#define glFenceSync bvr::gl::glFenceSync
#define glFramebufferTexture2D bvr::gl::glFramebufferTexture2D
#define glGenBuffers bvr::gl::glGenBuffers
#define glGenerateMipmap bvr::gl::glGenerateMipmap
#define glGenFramebuffers bvr::gl::glGenFramebuffers
#define glGetProgramiv bvr::gl::glGetProgramiv
#define glGetShaderInfoLog bvr::gl::glGetShaderInfoLog
#define glGetShaderiv bvr::gl::glGetShaderiv
#define glGetUniformLocation bvr::gl::glGetUniformLocation
#define glLinkProgram bvr::gl::glLinkProgram
#define glMapBufferRange bvr::gl::glMapBufferRange
#define glShaderSource bvr::gl::glShaderSource
#define glUniform1f bvr::gl::glUniform1f
#define glUniform1i bvr::gl::glUniform1i
#define glUniform2f bvr::gl::glUniform2f
#define glUniform2fv bvr::gl::glUniform2fv
#define glUniform2i bvr::gl::glUniform2i
#define glUniform4i bvr::gl::glUniform4i
#define glUnmapBuffer bvr::gl::glUnmapBuffer
#define glUseProgram bvr::gl::glUseProgram
#define glWaitSync bvr::gl::glWaitSync

#else

#define GL_GLEXT_PROTOTYPES
#include <GL/gl.h>
#include <GL/glext.h>

namespace bvr {
namespace gl {
inline bool load() { return true; }
}  // namespace gl
}  // namespace bvr

#endif
