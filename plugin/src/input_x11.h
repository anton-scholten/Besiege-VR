// Input through XTest: X11 desktops, and Wayland ones where Besiege runs under XWayland.
#pragma once

#include "input.h"

#include <memory>

namespace bvr {

class X11Input : public Input {
public:
    X11Input();
    ~X11Input() override;

    bool open() override;
    void moveTo(uintptr_t window, int x, int y) override;
    void button(int button, bool down) override;
    void key(const std::string& name, bool down) override;
    void wheel(int steps) override;
    bool pointer(uintptr_t window, int& x, int& y) override;
    void gameSize(int w, int h) override;

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace bvr
