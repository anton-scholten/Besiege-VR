#include "input_win.h"

#include <windows.h>

#include <cstring>

namespace bvr {

struct WinInput::Impl {
    int gameW = 0, gameH = 0;  // the game's pixels (0: same as the window's)

    // The window's client size, or false when it is the game's (nothing to scale).
    bool windowSize(HWND w, int& ww, int& wh) {
        if (gameW <= 0 || gameH <= 0) return false;
        RECT r;
        if (!GetClientRect(w, &r)) return false;
        ww = r.right - r.left;
        wh = r.bottom - r.top;
        if (ww <= 0 || wh <= 0) return false;
        return ww != gameW || wh != gameH;
    }
};

WinInput::WinInput() : impl_(new Impl) {}
WinInput::~WinInput() = default;

bool WinInput::open() { return true; }

void WinInput::moveTo(uintptr_t window, int x, int y) {
    HWND w = HWND(window);
    if (!w) return;
    int ww, wh;
    if (impl_->windowSize(w, ww, wh)) {
        // The middle of the game's pixel in the window's; pointer() maps it back to the same one.
        x = int((x + 0.5) * ww / impl_->gameW);
        y = int((y + 0.5) * wh / impl_->gameH);
    }
    POINT p{x, y};
    if (!ClientToScreen(w, &p)) return;
    SetCursorPos(p.x, p.y);
}

void WinInput::button(int button, bool down) {
    INPUT in;
    memset(&in, 0, sizeof in);
    in.type = INPUT_MOUSE;
    switch (button) {
    case 1: in.mi.dwFlags = down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP; break;
    case 2: in.mi.dwFlags = down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP; break;
    case 3: in.mi.dwFlags = down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP; break;
    default: return;
    }
    SendInput(1, &in, sizeof in);
}

// The X keysym names Input::key takes, as Windows virtual keys. Controllers hand their keys to
// the mod as bits now, so only these few are ever asked for.
static WORD virtualKey(const std::string& name) {
    if (name.size() == 1) {
        char c = name[0];
        if (c >= 'a' && c <= 'z') return WORD('A' + (c - 'a'));
        if (c >= 'A' && c <= 'Z') return WORD(c);
        if (c >= '0' && c <= '9') return WORD(c);
    }
    static const struct { const char* name; WORD vk; } table[] = {
        {"space", VK_SPACE}, {"Escape", VK_ESCAPE}, {"Delete", VK_DELETE}, {"Return", VK_RETURN},
        {"Tab", VK_TAB}, {"BackSpace", VK_BACK}, {"Shift_L", VK_LSHIFT}, {"Shift_R", VK_RSHIFT},
        {"Control_L", VK_LCONTROL}, {"Control_R", VK_RCONTROL}, {"Alt_L", VK_LMENU}, {"Alt_R", VK_RMENU},
        {"Up", VK_UP}, {"Down", VK_DOWN}, {"Left", VK_LEFT}, {"Right", VK_RIGHT},
        {"F1", VK_F1}, {"F2", VK_F2}, {"F3", VK_F3}, {"F4", VK_F4}, {"F5", VK_F5}, {"F6", VK_F6},
        {"F7", VK_F7}, {"F8", VK_F8}, {"F9", VK_F9}, {"F10", VK_F10}, {"F11", VK_F11}, {"F12", VK_F12},
    };
    for (const auto& k : table)
        if (name == k.name) return k.vk;
    return 0;
}

void WinInput::key(const std::string& name, bool down) {
    WORD vk = virtualKey(name);
    if (!vk) return;
    INPUT in;
    memset(&in, 0, sizeof in);
    in.type = INPUT_KEYBOARD;
    in.ki.wVk = vk;
    in.ki.wScan = WORD(MapVirtualKeyW(vk, MAPVK_VK_TO_VSC));
    in.ki.dwFlags = down ? 0 : KEYEVENTF_KEYUP;
    SendInput(1, &in, sizeof in);
}

void WinInput::wheel(int steps) {
    if (!steps) return;
    INPUT in;
    memset(&in, 0, sizeof in);
    in.type = INPUT_MOUSE;
    in.mi.dwFlags = MOUSEEVENTF_WHEEL;
    in.mi.mouseData = DWORD(steps * WHEEL_DELTA);  // positive scrolls up, as X's button 4
    SendInput(1, &in, sizeof in);
}

bool WinInput::pointer(uintptr_t window, int& x, int& y) {
    HWND w = HWND(window);
    POINT p;
    if (!w || !GetCursorPos(&p) || !ScreenToClient(w, &p)) return false;
    x = p.x;
    y = p.y;
    int ww, wh;
    if (impl_->windowSize(w, ww, wh)) {
        x = int((x + 0.5) * impl_->gameW / ww);
        y = int((y + 0.5) * impl_->gameH / wh);
    }
    return true;
}

void WinInput::gameSize(int w, int h) {
    impl_->gameW = w;
    impl_->gameH = h;
}

}  // namespace bvr
