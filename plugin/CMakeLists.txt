cmake_minimum_required(VERSION 3.16)
project(besiege-vr CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE Release)
endif()

if(WIN32)
    # Windows: cross-built with mingw-w64 (tools/build-windows.sh, cmake/mingw-w64.cmake).
    # besiegevr.dll beside openxr_loader.dll in Besiege_Data/Plugins/x86_64. Everything of
    # mingw's is linked in (no libstdc++/libgcc/winpthread DLLs to ship). The OpenXR loader is
    # Khronos' Windows build, linked straight from the DLL (OPENXR_LOADER_DLL).
    set(OPENXR_LOADER_DLL "" CACHE FILEPATH "openxr_loader.dll for Windows")
    if(NOT OPENXR_LOADER_DLL)
        message(FATAL_ERROR "set OPENXR_LOADER_DLL to Khronos' openxr_loader.dll (Windows, x64)")
    endif()
    add_library(besiegevr SHARED
        src/plugin.cpp
        src/fetch.cpp
        src/steamvr.cpp
        src/link.cpp
        src/xr_core.cpp
        src/controllers.cpp
        src/render_models.cpp
        src/backend_unity_gl.cpp
        src/gl_win.cpp
        src/input_win.cpp
    )
    set_target_properties(besiegevr PROPERTIES PREFIX "" CXX_VISIBILITY_PRESET hidden VISIBILITY_INLINES_HIDDEN ON)
    target_compile_definitions(besiegevr PRIVATE WIN32_LEAN_AND_MEAN NOMINMAX _WIN32_WINNT=0x0601)
    target_compile_options(besiegevr PRIVATE -Wall -Wextra -Wno-missing-field-initializers -Wno-cast-function-type)
    target_include_directories(besiegevr BEFORE PRIVATE
        ${CMAKE_CURRENT_SOURCE_DIR}/third_party/openxr/include)
    target_link_options(besiegevr PRIVATE -static -static-libstdc++ -static-libgcc)
    target_link_libraries(besiegevr PRIVATE ${OPENXR_LOADER_DLL} opengl32 winhttp advapi32)
    return()
endif()

find_package(PkgConfig REQUIRED)
pkg_check_modules(DEPS REQUIRED openxr x11 gl)
find_package(Threads REQUIRED)

# The native plugin: Besiege VR's OpenXR side, inside the game (src/plugin.cpp). Unity loads
# it from Besiege_Data/Plugins/x86_64. Steam's container (soldier) has no libjsoncpp, which
# Debian's OpenXR loader needs, so both are copied beside the plugin (tools/install.sh) and
# found through RUNPATH $ORIGIN; jsoncpp is listed first so the loader's need for it is met
# by the soname already loaded. libstdc++ is linked in: the container's may be older, and
# nothing of ours may clash with the game's symbols, so only bvr_* and Unity's entry points
# are exported.
# OpenXR structs are initialised as {XR_TYPE_...}; that is the idiom, not a bug.
# The OpenXR headers come from the vendored SDK, ahead of the system's: distributions ship
# older ones, without XR_EXT_render_model. Headers only; the system loader is still used,
# and extension functions are looked up through xrGetInstanceProcAddr. XTest is linked by
# soname: its header is only in libxtst-dev, and input_x11.cpp declares the calls it uses.
add_library(besiegevr SHARED
    src/plugin.cpp
    src/fetch.cpp
    src/steamvr.cpp
    src/link.cpp
    src/x11_errors.cpp
    src/xr_core.cpp
    src/controllers.cpp
    src/render_models.cpp
    src/backend_unity_gl.cpp
    src/input_x11.cpp
)
set_target_properties(besiegevr PROPERTIES CXX_VISIBILITY_PRESET hidden VISIBILITY_INLINES_HIDDEN ON
    BUILD_RPATH "$ORIGIN" INSTALL_RPATH "$ORIGIN")
target_compile_options(besiegevr PRIVATE -Wall -Wextra -Wno-missing-field-initializers ${DEPS_CFLAGS_OTHER})
target_include_directories(besiegevr BEFORE PRIVATE
    ${CMAKE_CURRENT_SOURCE_DIR}/third_party/openxr/include)
target_include_directories(besiegevr PRIVATE ${DEPS_INCLUDE_DIRS})
target_link_options(besiegevr PRIVATE -static-libstdc++ -static-libgcc -Wl,--exclude-libs,ALL -Wl,--no-undefined)
target_link_libraries(besiegevr PRIVATE -lGL -lX11 -l:libXtst.so.6
    -Wl,--no-as-needed -l:libjsoncpp.so.26 -l:libopenxr_loader.so.1 -Wl,--as-needed Threads::Threads ${CMAKE_DL_LIBS})
