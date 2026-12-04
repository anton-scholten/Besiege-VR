cmake_minimum_required(VERSION 3.16)
project(besiege-vr-helper CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE Release)
endif()

find_package(PkgConfig REQUIRED)
pkg_check_modules(DEPS REQUIRED openxr x11 xext gl)
find_package(Threads REQUIRED)

add_executable(besiege-vr-helper
    src/main.cpp
    src/launch.cpp
    src/http_server.cpp
    src/capture_x11.cpp
    src/x11_errors.cpp
    src/stamp.cpp
    src/xr_core.cpp
    src/controllers.cpp
    src/render_models.cpp
    src/backend_gl_x11.cpp
    src/input_x11.cpp
)
# OpenXR structs are initialised as {XR_TYPE_...}; that is the idiom, not a bug.
target_compile_options(besiege-vr-helper PRIVATE -Wall -Wextra -Wno-missing-field-initializers ${DEPS_CFLAGS_OTHER})
# The OpenXR headers come from the vendored SDK, ahead of the system's: distributions ship
# older ones, without XR_EXT_render_model. Headers only; the system loader is still used,
# and extension functions are looked up through xrGetInstanceProcAddr.
target_include_directories(besiege-vr-helper BEFORE PRIVATE
    ${CMAKE_CURRENT_SOURCE_DIR}/third_party/openxr_loader_windows-1.1.63/include)
target_include_directories(besiege-vr-helper PRIVATE ${DEPS_INCLUDE_DIRS})
# XTest is linked by soname: its header is only in libxtst-dev, and input_x11.cpp
# declares the four calls it uses itself.
target_link_libraries(besiege-vr-helper PRIVATE ${DEPS_LINK_LIBRARIES} -l:libXtst.so.6 Threads::Threads)

# The native plugin: the same OpenXR side, inside the game (src/plugin.cpp). Unity loads it
# from Besiege_Data/Plugins/x86_64. Steam's container (soldier) has no libjsoncpp, which
# Debian's OpenXR loader needs, so both are copied beside the plugin (tools/install.sh) and
# found through RUNPATH $ORIGIN; jsoncpp is listed first so the loader's need for it is met
# by the soname already loaded. libstdc++ is linked in: the container's may be older, and
# nothing of ours may clash with the game's symbols, so only bvr_* and Unity's entry points
# are exported.
add_library(besiegevr SHARED
    src/plugin.cpp
    src/launch.cpp
    src/http_server.cpp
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
    ${CMAKE_CURRENT_SOURCE_DIR}/third_party/openxr_loader_windows-1.1.63/include)
target_include_directories(besiegevr PRIVATE ${DEPS_INCLUDE_DIRS})
target_link_options(besiegevr PRIVATE -static-libstdc++ -static-libgcc -Wl,--exclude-libs,ALL -Wl,--no-undefined)
target_link_libraries(besiegevr PRIVATE -lGL -lX11 -l:libXtst.so.6
    -Wl,--no-as-needed -l:libjsoncpp.so.26 -l:libopenxr_loader.so.1 -Wl,--as-needed Threads::Threads)
