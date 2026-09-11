// Input through SendInput, for the Windows helper.
#pragma once

#include "input.h"

namespace bvr {

class WinInput : public Input {
public:
    bool open() override;
    void moveTo(uintptr_t window, int x, int y) override;
    void button(int button, bool down) override;
    void key(const std::string& name, bool down) override;
    void wheel(int steps) override;
    bool pointer(uintptr_t window, int& x, int& y) override;
};

}  // namespace bvr
