/*
 * C interface of jamesdsp.dll: libjamesdsp and the impulse response reader.
 * Ported from the JNI layer of Tone for Android (GPL-3.0).
 *
 * Functions that return int32_t return 1 for success and 0 for failure unless said otherwise.
 * A null handle is always a failure. Only tone_jdsp_try_process may be called from an audio thread.
 */
#pragma once

#include <stddef.h>
#include <stdint.h>

#if !defined(TONE_JDSP_BUILD)
#define TONE_JDSP_API /* programs that use the library take the functions with GetProcAddress or dlsym */
#elif defined(_WIN32)
#define TONE_JDSP_API __declspec(dllexport)
#else
#define TONE_JDSP_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct ToneJdsp ToneJdsp;

/* A new engine at 48 kHz with every effect off; null if it cannot be created. */
TONE_JDSP_API ToneJdsp* tone_jdsp_alloc(void);
TONE_JDSP_API void tone_jdsp_free(ToneJdsp* self);

/* Processes interleaved stereo. Returns 0, leaving out untouched, when a parameter change keeps the engine busy
 * for more than a few milliseconds. */
TONE_JDSP_API int32_t tone_jdsp_try_process(ToneJdsp* self, const float* in, float* out, int32_t frames);
/* Reads and clears the left and right peak ahead of the limiter. Call from the processing thread. */
TONE_JDSP_API void tone_jdsp_get_pre_limiter_peaks(ToneJdsp* self, float* out2);
TONE_JDSP_API float tone_jdsp_get_limiter_gain_reduction_db(ToneJdsp* self);

TONE_JDSP_API void tone_jdsp_set_sampling_rate(ToneJdsp* self, float sample_rate, int32_t force_refresh);
TONE_JDSP_API int32_t tone_jdsp_set_limiter(ToneJdsp* self, float threshold_db, float release_ms);
TONE_JDSP_API int32_t tone_jdsp_set_limiter_true_peak(ToneJdsp* self, int32_t enable);
TONE_JDSP_API int32_t tone_jdsp_set_post_gain(ToneJdsp* self, float gain_db);
TONE_JDSP_API int32_t tone_jdsp_set_graphic_eq(ToneJdsp* self, int32_t enable, const char* graphic_eq);
/* length is the number of floats in impulse_response. */
TONE_JDSP_API int32_t tone_jdsp_set_convolver(ToneJdsp* self, int32_t enable, const float* impulse_response,
                                              int32_t length, int32_t channels, int32_t frames);
/* The HRTF data is shared by every engine. */
TONE_JDSP_API int32_t tone_jdsp_load_hrtf_blobs(const uint8_t* short_flac, size_t short_length,
                                                const uint8_t* long_flac, size_t long_length);
TONE_JDSP_API int32_t tone_jdsp_set_crossfeed(ToneJdsp* self, int32_t enable, int32_t mode,
                                              int32_t custom_fcut, int32_t custom_feed);
TONE_JDSP_API int32_t tone_jdsp_set_reverb(ToneJdsp* self, int32_t enable, int32_t preset);
TONE_JDSP_API int32_t tone_jdsp_set_stereo_enhancement(ToneJdsp* self, int32_t enable, float level);
/* Returns 0 when the .vdc text cannot be loaded; the effect is then off. */
TONE_JDSP_API int32_t tone_jdsp_set_vdc(ToneJdsp* self, int32_t enable, const char* vdc_contents);
/* bands holds seven frequencies followed by seven gains (count 14); null switches the effect off. */
TONE_JDSP_API int32_t tone_jdsp_set_compander(ToneJdsp* self, int32_t enable, float time_constant, int32_t granularity,
                                              int32_t tf_resolution, const double* bands, int32_t count);
TONE_JDSP_API int32_t tone_jdsp_set_vacuum_tube(ToneJdsp* self, int32_t enable, float level_db);
TONE_JDSP_API int32_t tone_jdsp_set_virtual_bass(ToneJdsp* self, int32_t enable, float strength, float cutoff_hz);
TONE_JDSP_API int32_t tone_jdsp_set_dynamic_loudness(ToneJdsp* self, int32_t enable, double reference_spl, double strength);
TONE_JDSP_API void tone_jdsp_set_dynamic_loudness_volume_attenuation(ToneJdsp* self, double attenuation_db);
TONE_JDSP_API int32_t tone_jdsp_set_ear_safety(ToneJdsp* self, int32_t enable, int32_t auto_guard, int32_t spike_guard,
                                               double max_spl_db, double ceiling_dba);
TONE_JDSP_API void tone_jdsp_set_ear_safety_volume(ToneJdsp* self, double volume_db);
TONE_JDSP_API void tone_jdsp_set_ear_safety_speaker_paused(ToneJdsp* self, int32_t paused);
TONE_JDSP_API float tone_jdsp_get_ear_safety_estimated_dba(ToneJdsp* self);
TONE_JDSP_API float tone_jdsp_get_ear_safety_reduction_db(ToneJdsp* self);

/*
 * slot 0 is Depth surround, 1 to 3 the user's stack; they run in that order. Returns 0 for a bad handle or slot.
 * When a script was compiled, *result_code gets the parser's code (above 0 is success) and error_text the
 * compiler's message, if any. Otherwise *result_code is 0 and error_text is empty.
 */
TONE_JDSP_API int32_t tone_jdsp_set_liveprog(ToneJdsp* self, int32_t slot, int32_t enable, const char* script,
                                             int32_t* result_code, char* error_text, int32_t error_capacity);
/* Whether the slot's script was switched off for giving invalid samples since the last call. */
TONE_JDSP_API int32_t tone_jdsp_take_liveprog_invalid(ToneJdsp* self, int32_t slot);

/*
 * Reads a wav, irs, flac or mp3 impulse response (path in UTF-8), resampled to target_rate. conv_mode: 0 as is,
 * 1 trimmed, 2 minimum phase. advanced holds six values (start and end cut in dB, four channel shifts).
 * info receives channels, frames, a checksum and whether the advanced values were valid. Returns
 * channels * frames interleaved floats to be released with tone_jdsp_free_buffer, or null.
 */
TONE_JDSP_API float* tone_jdsp_read_impulse_response(const char* path, int32_t target_rate, int32_t* info4,
                                                     int32_t conv_mode, const int32_t* advanced6);
TONE_JDSP_API void tone_jdsp_free_buffer(float* buffer);

#ifdef __cplusplus
}
#endif
