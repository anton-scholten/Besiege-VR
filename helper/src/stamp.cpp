#include "stamp.h"

namespace bvr {

uint32_t stampCheck(uint32_t id) {
    return (id ^ (id >> 16) ^ 0x5A5Au) & 0xFFFFu;
}

bool decodeStamp(const uint8_t* bgra, int width, int height, int stride,
                 int originX, int originY, const Layout& layout, uint32_t& id) {
    if (!bgra || layout.bits != 64) return false;
    uint64_t code = 0;
    int py = layout.stampY + layout.cell / 2 - originY;
    if (py < 0 || py >= height) return false;
    for (int i = 0; i < 64; i++) {
        int px = layout.stampX + i * layout.cell + layout.cell / 2 - originX;
        if (px < 0 || px >= width) return false;
        const uint8_t* p = bgra + py * stride + px * 4;
        if (p[1] > 127) code |= uint64_t(1) << i;
    }
    if ((code & 0xFF) != 0xB2 || (code >> 56) != 0x4D) return false;
    uint32_t value = uint32_t(code >> 8);
    if (((code >> 40) & 0xFFFF) != stampCheck(value)) return false;
    id = value;
    return true;
}

}  // namespace bvr
