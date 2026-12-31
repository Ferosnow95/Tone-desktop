// Tone engine: flat C API consumed by the Tone app through P/Invoke.
#pragma once

#include <stddef.h>
#include <stdint.h>

#include "tone_afx.h"

#ifdef __cplusplus
extern "C" {
#endif

#ifndef _WIN32
#define TONE_API __attribute__((visibility("default"))) /* the Linux test build */
#elif defined(TONE_ENGINE_EXPORTS)
#define TONE_API __declspec(dllexport)
#else
#define TONE_API __declspec(dllimport)
#endif

#define TONE_API_VERSION 1

/* Returns the engine API version (TONE_API_VERSION). */
TONE_API int32_t tone_api_version(void);

/* Returns a static, null-terminated UTF-8 version string such as "0.1.0". */
TONE_API const char* tone_version(void);

/* Status codes. Functions that return int32_t return TONE_OK or a negative code. */
#define TONE_OK 0
#define TONE_ERR_NOT_INITIALIZED (-1)
#define TONE_ERR_INIT_FAILED (-2)
#define TONE_ERR_INVALID_ARG (-3)
#define TONE_ERR_IO (-4)
#define TONE_ERR_DSP (-5)
#define TONE_ERR_NO_DEVICE (-6)
#define TONE_ERR_EXCLUDED (-7)

/*
 * Starts the engine: brings up audiopassthru and the DSP, and starts the
 * worker thread that pumps the passthru timer (every 100 ms while power is on,
 * as the FxSound app does). Safe to call again once initialised.
 * Returns TONE_OK, or TONE_ERR_INIT_FAILED if the system audio configuration
 * could not be initialised (for example, the FxSound driver is missing).
 */
TONE_API int32_t tone_init(void);

/* Turns processing off, restores the default playback device and releases the engine. */
TONE_API void tone_shutdown(void);

/* Turns processing on (non-zero) or off (zero). */
TONE_API int32_t tone_set_power(int32_t on);

/* Writes 1 to *on when processing is on, 0 when off. */
TONE_API int32_t tone_get_power(int32_t* on);

/* Effects: index matches DfxDsp::Effect. Values run from 0 to 10, as in FxSound. */
#define TONE_EFFECT_FIDELITY 0
#define TONE_EFFECT_AMBIENCE 1
#define TONE_EFFECT_SURROUND 2
#define TONE_EFFECT_DYNAMIC_BOOST 3
#define TONE_EFFECT_BASS 4
#define TONE_EFFECT_COUNT 5

TONE_API int32_t tone_get_effect(int32_t effect, float* value);
TONE_API int32_t tone_set_effect(int32_t effect, float value);

/* Equalizer. Band indexes run from 0 to count - 1; gain is boost/cut in dB, frequency in Hz. */
TONE_API int32_t tone_get_eq_band_count(int32_t* count);
TONE_API int32_t tone_set_eq_band_count(int32_t count);
TONE_API int32_t tone_get_eq_band_frequency(int32_t band, float* hz);
TONE_API int32_t tone_set_eq_band_frequency(int32_t band, float hz);
TONE_API int32_t tone_get_eq_band_frequency_range(int32_t band, float* min_hz, float* max_hz);
TONE_API int32_t tone_get_eq_band_gain(int32_t band, float* db);
TONE_API int32_t tone_set_eq_band_gain(int32_t band, float db);

/* Output gain in dB (-24..12), left/right balance in dB (-12..12, negative = left),
 * and the EQ filter Q multiplier (0.1..4). Used for auto-headroom and AutoEQ. */
TONE_API int32_t tone_get_master_gain(float* db);
TONE_API int32_t tone_set_master_gain(float db);
TONE_API int32_t tone_set_balance(float db);
TONE_API int32_t tone_set_filter_q(float multiplier);

/*
 * The chain after the FxSound effects: preamp and balance, the filter bank, Tone's sound engine (jamesdsp.dll,
 * next to this DLL) and the fades. All tone_chain_* functions are to be called from one control thread.
 * They return TONE_ERR_NOT_INITIALIZED before tone_init (and, for engine functions, when there is no engine)
 * and TONE_ERR_DSP when the engine refuses. Effect parameters and their ranges are those of tone_jdsp.h.
 */
#define TONE_CHAIN_ENGINE_OK 0
#define TONE_CHAIN_ENGINE_MISSING 1       /* jamesdsp.dll could not be loaded */
#define TONE_CHAIN_ENGINE_CREATE_FAILED 2

typedef struct ToneChainStatus {
    uint32_t generation;    /* goes up with every new engine (sample rate change): apply its settings again */
    int32_t rate;
    int32_t channels;
    int32_t engine_ready;   /* an engine at the current rate exists; audio passes dry until then */
    int32_t engine_error;   /* TONE_CHAIN_ENGINE_* */
    int32_t invalid;        /* something produced invalid audio, which was silenced */
    int32_t missed_blocks;  /* blocks passed dry because a settings change held the engine */
    float load_percent;     /* share of real time the chain takes */
    int32_t delay_frames;   /* the chain's own constant delay */
    int32_t compander_frames; /* further delay of the multiband compander while it is on, measured on the engine */
} ToneChainStatus;

TONE_API int32_t tone_chain_status(ToneChainStatus* status);
/* Preamp with balance, in dB per channel; ramped over one block. */
TONE_API int32_t tone_chain_set_gain(float left_db, float right_db);
/* Biquads as b0, b1, b2, a1, a2 (five doubles each, up to 128 per side); the new set is faded in. */
TONE_API int32_t tone_chain_set_filters(const double* left, int32_t left_count, const double* right, int32_t right_count);
/* Fades the engine out (on) or back in around a slow change. *acked is 1 once the audio thread has let go. */
TONE_API int32_t tone_chain_gate(int32_t on, int32_t timeout_ms, int32_t* acked);
/* A/B comparison with the unprocessed signal, matched in loudness. */
TONE_API int32_t tone_chain_compare(int32_t on);
/* Linear peaks since the last call: input L, R, before the limiter L, R, output L, R. */
TONE_API int32_t tone_chain_take_peaks(float* out6);
/* Current limiter gain reduction in dB, 0 or negative. */
TONE_API int32_t tone_chain_limiter_reduction(float* db);
/* The last frames of output as interleaved stereo (at most 8192); *written gets how many. */
TONE_API int32_t tone_chain_read_tap(float* out, int32_t frames, int32_t* written);

TONE_API int32_t tone_chain_set_limiter(float threshold_db, float release_ms);
TONE_API int32_t tone_chain_set_limiter_true_peak(int32_t enable);
TONE_API int32_t tone_chain_set_post_gain(float gain_db);
TONE_API int32_t tone_chain_set_graphic_eq(int32_t enable, const char* graphic_eq_utf8);
TONE_API int32_t tone_chain_set_convolver(int32_t enable, const float* impulse_response, int32_t length,
                                          int32_t channels, int32_t frames);
TONE_API int32_t tone_chain_load_hrtf_blobs(const uint8_t* short_flac, size_t short_length,
                                            const uint8_t* long_flac, size_t long_length);
TONE_API int32_t tone_chain_set_crossfeed(int32_t enable, int32_t mode, int32_t custom_fcut, int32_t custom_feed);
TONE_API int32_t tone_chain_set_reverb(int32_t enable, int32_t preset);
TONE_API int32_t tone_chain_set_stereo_enhancement(int32_t enable, float level);
TONE_API int32_t tone_chain_set_vdc(int32_t enable, const char* vdc_contents_utf8);
TONE_API int32_t tone_chain_set_compander(int32_t enable, float time_constant, int32_t granularity,
                                          int32_t tf_resolution, const double* bands, int32_t count);
TONE_API int32_t tone_chain_set_vacuum_tube(int32_t enable, float level_db);
TONE_API int32_t tone_chain_set_virtual_bass(int32_t enable, float strength, float cutoff_hz);
TONE_API int32_t tone_chain_set_dynamic_loudness(int32_t enable, double reference_spl, double strength);
TONE_API int32_t tone_chain_set_dynamic_loudness_volume_attenuation(double attenuation_db);
TONE_API int32_t tone_chain_set_ear_safety(int32_t enable, int32_t auto_guard, int32_t spike_guard,
                                           double max_spl_db, double ceiling_dba);
TONE_API int32_t tone_chain_set_ear_safety_volume(double volume_db);
TONE_API int32_t tone_chain_set_ear_safety_speaker_paused(int32_t paused);
TONE_API int32_t tone_chain_get_ear_safety(float* estimated_dba, float* reduction_db);
TONE_API int32_t tone_chain_set_liveprog(int32_t slot, int32_t enable, const char* script_utf8,
                                         int32_t* result_code, char* error_text, int32_t error_capacity);
TONE_API int32_t tone_chain_take_liveprog_invalid(int32_t slot, int32_t* invalid);
TONE_API int32_t tone_chain_read_impulse_response(const char* path_utf8, int32_t target_rate, int32_t* info4,
                                                  int32_t conv_mode, const int32_t* advanced6, float** data);
TONE_API int32_t tone_chain_free_buffer(float* buffer);

/*
 * The session effects (engine/androidfx), after the sound engine. params may be NULL to keep the previous ones.
 * TONE_ERR_NOT_INITIALIZED when there is no engine, or its rate is above 192 kHz.
 */
TONE_API int32_t tone_chain_set_session_reverb(const tone_reverb* params, int32_t on);
TONE_API int32_t tone_chain_set_session_virtualizer(int32_t on, int32_t strength);
TONE_API int32_t tone_chain_set_session_loudness(int32_t on, int32_t gain_mb);
TONE_API int32_t tone_chain_set_session_dynamics(const tone_dynamics* params, int32_t on);

/* For tests without a device: makes the chain (no tone_init), and runs audio through it and its meters on the
 * calling thread. */
TONE_API int32_t tone_chain_test_create(void);
TONE_API int32_t tone_chain_test_process(float* samples, int32_t frames, int32_t channels, int32_t rate);

/* Output meters after the whole chain. Peaks, true peak, clipped samples and gain reduction
 * are since the previous call; loudness is momentary (400 ms) and short-term (3 s) LUFS. */
typedef struct ToneMeters {
    float peak_l;
    float peak_r;
    float true_peak_db;
    float lufs_momentary;
    float lufs_short;
    int32_t clipped_samples;
    float gain_reduction_db;
} ToneMeters;

TONE_API int32_t tone_get_meters(ToneMeters* meters);

/*
 * Presets. All strings are UTF-16 (wchar_t on Windows). Preset files are ".fac".
 * tone_save_preset writes <dir>\<name>.fac. tone_export_preset writes a copy of
 * a stored preset into dir. tone_import_preset reads the name from an external
 * preset file and copies it to <presets_dir>\<name>.fac, returning the name in
 * name_out (may be null). tone_get_preset_name reads a preset file's display name.
 * Name buffers receive a null-terminated string, truncated to capacity.
 */
TONE_API int32_t tone_load_preset(const wchar_t* path);
TONE_API int32_t tone_save_preset(const wchar_t* name, const wchar_t* dir);
TONE_API int32_t tone_export_preset(const wchar_t* source_path, const wchar_t* name, const wchar_t* dir);
TONE_API int32_t tone_import_preset(const wchar_t* file, const wchar_t* presets_dir,
                                    wchar_t* name_out, int32_t name_capacity);
TONE_API int32_t tone_get_preset_name(const wchar_t* path, wchar_t* name_out, int32_t name_capacity);

/*
 * Devices. The engine keeps an ordered list of every output device it has seen,
 * highest failover priority first (index 0), and saves it, with each device's
 * excluded flag, to %LOCALAPPDATA%\Tone\devices.txt. Devices are matched by
 * friendly name, as FxSound does.
 *
 * tone_refresh_devices re-reads the system devices, merges new ones into the list
 * and returns the list size. Index-based getters then read that snapshot.
 * Excluded devices are never chosen by tone_select_preferred_output and are
 * refused by tone_set_output.
 */
#define TONE_DEVICE_ID 0
#define TONE_DEVICE_NAME 1
#define TONE_DEVICE_FORM_FACTOR 2

#define TONE_DEVICE_CONNECTED 1
#define TONE_DEVICE_DEFAULT 2   /* system default playback device */
#define TONE_DEVICE_OUTPUT 4    /* device Tone is currently sending audio to */
#define TONE_DEVICE_EXCLUDED 8

TONE_API int32_t tone_refresh_devices(int32_t* count);
TONE_API int32_t tone_get_device_text(int32_t index, int32_t field, wchar_t* out, int32_t capacity);
TONE_API int32_t tone_get_device_flags(int32_t index, int32_t* flags);

/* Sends audio to the device with this id. Fails with TONE_ERR_EXCLUDED for excluded devices. */
TONE_API int32_t tone_set_output(const wchar_t* device_id);

/* Picks the highest-priority connected, non-excluded device and uses it. TONE_ERR_NO_DEVICE if none. */
TONE_API int32_t tone_select_preferred_output(void);

TONE_API int32_t tone_set_device_excluded(const wchar_t* device_id, int32_t excluded);

/* Moves the device to new_index in the priority list (0 = highest). */
TONE_API int32_t tone_set_device_priority(const wchar_t* device_id, int32_t new_index);

/* When non-zero, newly seen devices go to the top of the priority list instead of the bottom. */
TONE_API int32_t tone_set_prioritize_new_devices(int32_t enabled);

/* Removes a disconnected device from the list. */
TONE_API int32_t tone_forget_device(const wchar_t* device_id);

/*
 * Spectrum levels for a visualiser, as FxSound reads them: TONE_SPECTRUM_BANDS
 * values (roughly 0 to 1). Writes min(count, TONE_SPECTRUM_BANDS) values and
 * returns how many it wrote through *written (may be null). While power is off
 * every band reads 0.01, as in FxSound. Cheap enough to call every frame.
 */
#define TONE_SPECTRUM_BANDS 10
TONE_API int32_t tone_get_spectrum(float* values, int32_t count, int32_t* written);

#ifdef __cplusplus
}
#endif
