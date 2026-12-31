// The equalizer's bands as the sound engine's graphic EQ text.
#pragma once

#include <cmath>
#include <cstdio>
#include <string>

namespace tone {

// "GraphicEQ: f g; f g" for ascending frequencies; empty when every gain is zero (nothing to do).
inline std::string GraphicEqText(const float* hz, const float* db, int count)
{
    bool flat = true;
    for (int i = 0; i < count; i++) flat = flat && std::fabs(db[i]) < 0.005f;
    if (flat) return {};
    std::string text = "GraphicEQ: ";
    char point[64];
    for (int i = 0; i < count; i++) {
        std::snprintf(point, sizeof(point), "%s%.2f %.2f", i ? "; " : "", hz[i], db[i]);
        text += point;
    }
    return text;
}

}  // namespace tone
