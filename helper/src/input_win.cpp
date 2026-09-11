#include "input_win.h"

#define WIN32_LEAN_AND_MEAN
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>

namespace bvr {

namespace {

// The X keysym names the controllers use, as virtual keys.
WORD virtualKey(const std::string& name) {
    if (name.size() == 1) {
        char c = name[0];
        if (c >= 'a' && c <= 'z') return WORD('A' + (c - 'a'));
        if (c >= '0' && c <= '9') return WORD(c);
    }
    if (name == "space") return VK_SPACE;
    if (name == "Escape") return VK_ESCAPE;
    if (name == "Return") return VK_RETURN;
    if (name == "Tab") return VK_TAB;
    if (name == "Alt_L") return VK_LMENU;
    if (name == "Control_L") return VK_LCONTROL;
    if (name == "Shift_L") return VK_LSHIFT;
    return 0;
}

void send(INPUT& input) { SendInput(1, &input, sizeof(INPUT)); }

}  // namespace

bool WinInput::open() { return true; }

void WinInput::moveTo(uintptr_t window, int x, int y) {
    POINT p{x, y};
    if (!window || !ClientToScreen(HWND(window), &p)) return;
    // Absolute mouse coordinates run 0..65535 across the whole virtual desktop.
    int vx = GetSystemMetrics(SM_XVIRTUALSCREEN), vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
    int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN), vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
    if (vw < 2 || vh < 2) return;
    INPUT in{};
    in.type = INPUT_MOUSE;
    in.mi.dx = LONG((p.x - vx) * 65535.0 / (vw - 1));
    in.mi.dy = LONG((p.y - vy) * 65535.0 / (vh - 1));
    in.mi.dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK;
    send(in);
}

void WinInput::button(int button, bool down) {
    INPUT in{};
    in.type = INPUT_MOUSE;
    switch (button) {
        case 1: in.mi.dwFlags = down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP; break;
        case 2: in.mi.dwFlags = down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP; break;
        case 3: in.mi.dwFlags = down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP; break;
        default: return;
    }
    send(in);
}

void WinInput::key(const std::string& name, bool down) {
    WORD vk = virtualKey(name);
    if (!vk) return;
    // Scan codes, not virtual keys: games reading raw keyboard state see only these.
    INPUT in{};
    in.type = INPUT_KEYBOARD;
    in.ki.wScan = WORD(MapVirtualKeyW(vk, MAPVK_VK_TO_VSC));
    in.ki.dwFlags = KEYEVENTF_SCANCODE | (down ? 0 : KEYEVENTF_KEYUP);
    send(in);
}

bool WinInput::pointer(uintptr_t window, int& x, int& y) {
    POINT p;
    if (!window || !GetCursorPos(&p) || !ScreenToClient(HWND(window), &p)) return false;
    x = p.x;
    y = p.y;
    return true;
}

void WinInput::wheel(int steps) {
    INPUT in{};
    in.type = INPUT_MOUSE;
    in.mi.mouseData = DWORD(steps * WHEEL_DELTA);
    in.mi.dwFlags = MOUSEEVENTF_WHEEL;
    send(in);
}

}  // namespace bvr
