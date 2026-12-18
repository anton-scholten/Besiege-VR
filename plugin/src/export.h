// What the plugin exports to the mod (DllImport) and to Unity: only these, on either platform.
#pragma once

#ifdef _WIN32
#define BVR_EXPORT __declspec(dllexport)
#else
#define BVR_EXPORT __attribute__((visibility("default")))
#endif
