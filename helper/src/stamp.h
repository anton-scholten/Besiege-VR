// The pose stamp: a row of 64 black/white cells the mod draws under the eyes,
// naming the pose the frame was rendered with.
#pragma once

#include "common.h"

namespace bvr {

uint32_t stampCheck(uint32_t id);

// Reads the stamp out of a BGRA image whose top-left pixel is window pixel
// (originX, originY). False if the cells are not a valid stamp.
bool decodeStamp(const uint8_t* bgra, int width, int height, int stride,
                 int originX, int originY, const Layout& layout, uint32_t& id);

}  // namespace bvr
