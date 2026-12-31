// The functions of jamesdsp.dll, filled in by whoever loads it.
#pragma once

#include "tone_jdsp.h"

#define TONE_JDSP_FUNCTIONS(F)                                                                              \
    F(alloc) F(free) F(try_process) F(get_pre_limiter_peaks) F(get_limiter_gain_reduction_db)                \
    F(set_sampling_rate) F(set_limiter) F(set_limiter_true_peak) F(set_post_gain) F(set_graphic_eq)          \
    F(set_convolver) F(load_hrtf_blobs) F(set_crossfeed) F(set_reverb) F(set_stereo_enhancement) F(set_vdc)  \
    F(set_compander) F(set_vacuum_tube) F(set_virtual_bass) F(set_dynamic_loudness)                          \
    F(set_dynamic_loudness_volume_attenuation) F(set_ear_safety) F(set_ear_safety_volume)                    \
    F(set_ear_safety_speaker_paused) F(get_ear_safety_estimated_dba) F(get_ear_safety_reduction_db)          \
    F(set_liveprog) F(take_liveprog_invalid) F(read_impulse_response) F(free_buffer)

namespace tone {

struct JdspApi {
#define TONE_JDSP_MEMBER(name) decltype(&::tone_jdsp_##name) name = nullptr;
    TONE_JDSP_FUNCTIONS(TONE_JDSP_MEMBER)
#undef TONE_JDSP_MEMBER
};

}  // namespace tone
