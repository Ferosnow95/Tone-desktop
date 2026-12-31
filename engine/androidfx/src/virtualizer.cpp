/*
 * Sets up the LVM bundle as Android's wrapper does for a session that holds only the virtualizer
 * (headphone ConcertSound, with the headroom attenuation the wrapper applies). Taken from
 * frameworks/av media/libeffects/lvm/wrapper/Bundle/EffectBundle.cpp:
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
 * Changes: rewritten around the LVM calls, with the other bundle effects left out.
 */

#include <algorithm>
#include <cstring>

#include "LVM.h"
#include "rates.h"
#include "stages.h"

namespace toneafx {
namespace {

constexpr int kBands = 5;
/* (int)(LimitLevel_virtualizerContribution 1.9 + 0.99) */
constexpr int kHeadroomDb = 2;

}  // namespace

struct Virtualizer::Impl {
    LVM_Handle_t handle = LVM_NULL;
    LVM_ControlParams_t params{};
    LVM_EQNB_BandDef_t bands[kBands]{};
    int level = 0; /* wanted CS_EffectLevel */

    /* full range takes 32 blocks; at once, a large change clicks */
    void slew(bool all) {
        const int from = params.CS_EffectLevel;
        if (from == level) return;
        const int step = all ? 32767 : 1024;
        params.CS_EffectLevel = static_cast<LVM_UINT16>(std::clamp(level, from - step, from + step));
        LVM_SetControlParameters(handle, &params);
    }
    float in[2 * kFrames];
    float out[2 * kFrames];
};

std::unique_ptr<Virtualizer> Virtualizer::create(int rate) {
    std::unique_ptr<Virtualizer> v(new Virtualizer());
    v->d.reset(new Impl());
    Impl& d = *v->d;

    LVM_InstParams_t inst{};
    inst.BufferMode = LVM_UNMANAGED_BUFFERS;
    inst.MaxBlockSize = kFrames;
    inst.EQNB_NumBands = kBands;
    inst.PSA_Included = LVM_PSA_ON;
    if (LVM_GetInstanceHandle(&d.handle, &inst) != LVM_SUCCESS) return nullptr;

    static const LVM_UINT16 freq[kBands] = {60, 230, 910, 3600, 14000};
    LVM_ControlParams_t& p = d.params;
    p.OperatingMode = LVM_MODE_ON;
    p.SampleRate = nearestLvmRate(rate);
    p.SourceFormat = LVM_STEREO;
    p.SpeakerType = LVM_HEADPHONES;
    p.VirtualizerOperatingMode = LVM_MODE_ON;
    p.VirtualizerType = LVM_CONCERTSOUND;
    p.VirtualizerReverbLevel = 100;
    p.CS_EffectLevel = LVM_CS_EFFECT_NONE;
    p.EQNB_OperatingMode = LVM_EQNB_OFF;
    p.EQNB_NBands = kBands;
    p.pEQNB_BandDefinition = d.bands;
    for (int i = 0; i < kBands; ++i) {
        d.bands[i].Frequency = freq[i];
        d.bands[i].QFactor = 96;
        d.bands[i].Gain = 0;
    }
    p.VC_EffectLevel = -kHeadroomDb;
    p.VC_Balance = 0;
    p.TE_OperatingMode = LVM_TE_OFF;
    p.TE_EffectLevel = 0;
    p.PSA_Enable = LVM_PSA_OFF;
    p.PSA_PeakDecayRate = LVM_PSA_SPEED_MEDIUM;
    p.BE_OperatingMode = LVM_BE_OFF;
    p.BE_EffectLevel = 0;
    p.BE_CentreFreq = LVM_BE_CENTRE_90Hz;
    p.BE_HPF = LVM_BE_HPF_ON;
    p.NrChannels = 2;
    p.ChMask = AUDIO_CHANNEL_OUT_STEREO;
    if (LVM_SetControlParameters(d.handle, &p) != LVM_SUCCESS) return nullptr;

    LVM_HeadroomBandDef_t headroom[2] = {{20, 4999, 0}, {5000, 24000, 0}};
    LVM_HeadroomParams_t hp{};
    hp.pHeadroomDefinition = headroom;
    hp.Headroom_OperatingMode = LVM_HEADROOM_ON;
    hp.NHeadroomBands = 2;
    if (LVM_SetHeadroomParams(d.handle, &hp) != LVM_SUCCESS) return nullptr;

    LVM_SetVolumeNoSmoothing(d.handle, &p);
    /* the first block takes the settings, which is when the library builds its filters */
    std::memset(d.in, 0, sizeof(d.in));
    if (LVM_Process(d.handle, d.in, d.out, kFrames, 0) != LVM_SUCCESS) return nullptr;
    return v;
}

Virtualizer::~Virtualizer() {
    if (d && d->handle != LVM_NULL) LVM_DelInstanceHandle(&d->handle);
}

void Virtualizer::set(int strength) { d->level = (std::clamp(strength, 0, 1000) * 32767) / 1000; }

void Virtualizer::clear() {
    d->slew(true); /* nothing is heard yet */
    LVM_ClearAudioBuffers(d->handle);
}

void Virtualizer::process(const float* in, float* out) {
    d->slew(false);
    std::memcpy(d->in, in, sizeof(d->in));
    if (LVM_Process(d->handle, d->in, out, kFrames, 0) != LVM_SUCCESS)
        std::memcpy(out, in, sizeof(d->in));
}

}  // namespace toneafx
