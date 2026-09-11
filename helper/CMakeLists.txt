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
    src/http_server.cpp
    src/capture_x11.cpp
    src/x11_errors.cpp
    src/stamp.cpp
    src/xr_core.cpp
    src/controllers.cpp
    src/backend_gl_x11.cpp
    src/input_x11.cpp
)
# OpenXR structs are initialised as {XR_TYPE_...}; that is the idiom, not a bug.
target_compile_options(besiege-vr-helper PRIVATE -Wall -Wextra -Wno-missing-field-initializers ${DEPS_CFLAGS_OTHER})
target_include_directories(besiege-vr-helper PRIVATE ${DEPS_INCLUDE_DIRS})
# XTest is linked by soname: its header is only in libxtst-dev, and input_x11.cpp
# declares the four calls it uses itself.
target_link_libraries(besiege-vr-helper PRIVATE ${DEPS_LINK_LIBRARIES} -l:libXtst.so.6 Threads::Threads)
