/*
 * Drives LVREV the way Android's reverb wrapper does. The level conversions are taken from
 * frameworks/av media/libeffects/lvm/wrapper/Reverb/EffectReverb.cpp:
 *
 * Copyright (C) 2010-2010 NXP Software
 * Copyright (C) 2009 The Android Open Source Project
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *      http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
 * Changes: rewritten around the LVREV calls; added the delay before the reverb.
 */

#include <algorithm>
#include <cstring>
#include <type_traits>
#include <vector>

#include "LVREV.h"
#include "rates.h"
#include "stages.h"

namespace toneafx {
namespace {

constexpr float kSendLevel = 0.75f;
constexpr int kMaxReverbLevel = 2000;
constexpr int kMaxDelayMs = 100;

int convertLevel(int level) {
    static const int table[101] = {
            -12000, -4000, -3398, -3046, -2796, -2603, -2444, -2310, -2194, -2092, -2000, -1918,
            -1842,  -1773, -1708, -1648, -1592, -1540, -1490, -1443, -1398, -1356, -1316, -1277,
            -1240,  -1205, -1171, -1138, -1106, -1076, -1046, -1018, -990,  -963,  -938,  -912,
            -888,   -864,  -841,  -818,  -796,  -775,  -754,  -734,  -714,  -694,  -675,  -656,
            -638,   -620,  -603,  -585,  -568,  -552,  -536,  -520,  -504,  -489,  -474,  -459,
            -444,   -430,  -416,  -402,  -388,  -375,  -361,  -348,  -335,  -323,  -310,  -298,
            -286,   -274,  -262,  -250,  -239,  -228,  -216,  -205,  -194,  -184,  -173,  -162,
            -152,   -142,  -132,  -121,  -112,  -102,  -92,   -82,   -73,   -64,   -54,   -45,
            -36,    -27,   -18,   -9,    0};
    int i = 0;
    while (i < 100 && level > table[i]) ++i;
    return i;
}

int convertHfLevel(int level) {
    static const int table[97][2] = {
            {-10000, 50}, {-5000, 50},  {-4000, 50},  {-3000, 158}, {-2000, 502}, {-1000, 1666},
            {-900, 1897}, {-800, 2169}, {-700, 2496}, {-600, 2895}, {-500, 3400}, {-400, 4066},
            {-300, 5011}, {-200, 6537}, {-100, 9826}, {-99, 9881},  {-98, 9937},  {-97, 9994},
            {-96, 10052}, {-95, 10111}, {-94, 10171}, {-93, 10231}, {-92, 10293}, {-91, 10356},
            {-90, 10419}, {-89, 10484}, {-88, 10549}, {-87, 10616}, {-86, 10684}, {-85, 10753},
            {-84, 10823}, {-83, 10895}, {-82, 10968}, {-81, 11042}, {-80, 11117}, {-79, 11194},
            {-78, 11272}, {-77, 11352}, {-76, 11433}, {-75, 11516}, {-74, 11600}, {-73, 11686},
            {-72, 11774}, {-71, 11864}, {-70, 11955}, {-69, 12049}, {-68, 12144}, {-67, 12242},
            {-66, 12341}, {-65, 12443}, {-64, 12548}, {-63, 12654}, {-62, 12763}, {-61, 12875},
            {-60, 12990}, {-59, 13107}, {-58, 13227}, {-57, 13351}, {-56, 13477}, {-55, 13607},
            {-54, 13741}, {-53, 13878}, {-52, 14019}, {-51, 14164}, {-50, 14313}, {-49, 14467},
            {-48, 14626}, {-47, 14789}, {-46, 14958}, {-45, 15132}, {-44, 15312}, {-43, 15498},
            {-42, 15691}, {-41, 15890}, {-40, 16097}, {-39, 16311}, {-38, 16534}, {-37, 16766},
            {-36, 17007}, {-35, 17259}, {-34, 17521}, {-33, 17795}, {-32, 18081}, {-31, 18381},
            {-30, 18696}, {-29, 19027}, {-28, 19375}, {-27, 19742}, {-26, 20129}, {-25, 20540},
            {-24, 20976}, {-23, 21439}, {-22, 21934}, {-21, 22463}, {-20, 23031}, {-19, 23643},
            {-18, 23999}};
    int i = 0;
    while (i < 96 && level > table[i][0]) ++i;
    return table[i][1];
}

}  // namespace

struct Reverb::Impl {
    LVREV_Handle_t handle = LVM_NULL;
    LVREV_ControlParams_st params{}, target{};
    /* one block's move towards new settings: at once, the feedback and damping changes click */
    void slew(bool all) {
        bool changed = false;
        auto move = [&](auto& v, int to, int step) {
            const int from = static_cast<int>(v);
            if (from == to) return;
            const int next = all ? to : std::clamp(to, from - step, from + step);
            v = static_cast<std::remove_reference_t<decltype(v)>>(next);
            changed = true;
        };
        move(params.Level, target.Level, 1);
        move(params.LPF, static_cast<int>(target.LPF), std::max(50, static_cast<int>(params.LPF) / 16));
        move(params.T60, target.T60, std::max(20, params.T60 / 16));
        move(params.Damping, target.Damping, 1);
        move(params.Density, target.Density, 100);
        move(params.RoomSize, target.RoomSize, 100);
        if (changed) LVREV_SetControlParameters(handle, &params);
    }
    int rate = 48000;
    /* delay before the reverb: a ring of stereo frames */
    std::vector<float> ring;
    int ringFrames = 0, write = 0;
    int delay = 0, newDelay = 0;
    float send[2 * kFrames];
};

std::unique_ptr<Reverb> Reverb::create(int rate) {
    std::unique_ptr<Reverb> r(new Reverb());
    r->d.reset(new Impl());
    Impl& d = *r->d;
    d.rate = rate;
    d.ringFrames = rate / 1000 * (kMaxDelayMs + 1) + kFrames;
    d.ring.assign(2 * static_cast<size_t>(d.ringFrames), 0.0f);

    LVREV_InstanceParams_st inst{};
    inst.MaxBlockSize = kFrames;
    inst.SourceFormat = LVM_STEREO;
    inst.NumDelays = LVREV_DELAYLINES_4;
    if (LVREV_GetInstanceHandle(&d.handle, &inst) != LVREV_SUCCESS) return nullptr;

    d.params.OperatingMode = LVM_MODE_ON;
    d.params.SampleRate = nearestLvmRate(rate);
    d.params.SourceFormat = LVM_STEREO;
    d.params.Level = 0;
    d.params.LPF = 23999;
    d.params.HPF = 50;
    d.params.T60 = 1490;
    d.params.Density = 100;
    d.params.Damping = 21;
    d.params.RoomSize = 100;
    if (LVREV_SetControlParameters(d.handle, &d.params) != LVREV_SUCCESS) return nullptr;
    d.target = d.params;

    /* the first block takes the settings, which is when the library builds its filters */
    float silence[2 * kFrames] = {};
    float out[2 * kFrames];
    if (LVREV_Process(d.handle, silence, out, kFrames) != LVREV_SUCCESS) return nullptr;
    return r;
}

Reverb::~Reverb() {
    if (d && d->handle != LVM_NULL) LVREV_FreeInstance(d->handle);
}

void Reverb::set(const tone_reverb& p) {
    LVREV_ControlParams_st& next = d->target;
    next = d->params;
    next.Level = static_cast<LVM_UINT16>(convertLevel(p.room_mb + p.reverb_mb - kMaxReverbLevel));
    next.LPF = convertHfLevel(p.room_hf_mb);
    next.T60 = static_cast<LVM_UINT16>(std::clamp(p.decay_ms, 0, LVREV_MAX_T60));
    next.Damping = static_cast<LVM_UINT16>(std::clamp(p.decay_hf_ratio / 20, 0, 100));
    next.Density = static_cast<LVM_UINT16>(std::clamp(p.diffusion / 10, 0, 100));
    next.RoomSize = static_cast<LVM_UINT16>(std::clamp((p.density * 99) / 1000 + 1, 1, 100));
    d->newDelay = static_cast<int>(static_cast<long long>(std::clamp(p.reverb_delay_ms, 0, kMaxDelayMs)) *
                                   d->rate / 1000);
}

void Reverb::clear() {
    LVREV_ClearAudioBuffers(d->handle);
    std::fill(d->ring.begin(), d->ring.end(), 0.0f);
    d->slew(true); /* nothing is heard yet */
    d->delay = d->newDelay;
}

void Reverb::process(const float* in, float* wet) {
    Impl& s = *d;
    s.slew(false);
    const int n = s.ringFrames;
    for (int i = 0; i < kFrames; ++i) {
        const int w = (s.write + i) % n;
        s.ring[2 * w] = in[2 * i] * kSendLevel;
        s.ring[2 * w + 1] = in[2 * i + 1] * kSendLevel;
    }
    /* a new delay is taken over one block, from the old read point to the new one */
    for (int i = 0; i < kFrames; ++i) {
        const float t = static_cast<float>(i + 1) / kFrames;
        const int a = (s.write + i - s.delay + n) % n;
        const int b = (s.write + i - s.newDelay + n) % n;
        for (int c = 0; c < 2; ++c)
            s.send[2 * i + c] = s.ring[2 * a + c] + t * (s.ring[2 * b + c] - s.ring[2 * a + c]);
    }
    s.delay = s.newDelay;
    s.write = (s.write + kFrames) % n;
    if (LVREV_Process(s.handle, s.send, wet, kFrames) != LVREV_SUCCESS)
        std::memset(wet, 0, sizeof(float) * 2 * kFrames);
}

}  // namespace toneafx
