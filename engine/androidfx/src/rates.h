/* LVM works at a fixed list of rates. Every rate Windows mixes at from 44.1 to 192 kHz is on it;
 * any other rate takes the nearest entry, which shifts filter frequencies and times by the ratio. */
#pragma once

#include <cstdlib>

#include "LVM_Types.h"

namespace toneafx {

inline LVM_Fs_en nearestLvmRate(int rate) {
    static const struct {
        int hz;
        LVM_Fs_en fs;
    } table[] = {{8000, LVM_FS_8000},       {11025, LVM_FS_11025},   {12000, LVM_FS_12000},
                 {16000, LVM_FS_16000},     {22050, LVM_FS_22050},   {24000, LVM_FS_24000},
                 {32000, LVM_FS_32000},     {44100, LVM_FS_44100},   {48000, LVM_FS_48000},
                 {88200, LVM_FS_88200},     {96000, LVM_FS_96000},   {176400, LVM_FS_176400},
                 {192000, LVM_FS_192000}};
    LVM_Fs_en best = LVM_FS_48000;
    int diff = 1 << 30;
    for (const auto& e : table) {
        const int d = std::abs(e.hz - rate);
        if (d < diff) {
            diff = d;
            best = e.fs;
        }
    }
    return best;
}

}  // namespace toneafx
