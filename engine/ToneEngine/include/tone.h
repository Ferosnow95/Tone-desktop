// Tone engine: flat C API consumed by the Tone app through P/Invoke.
#pragma once

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#ifdef TONE_ENGINE_EXPORTS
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

#ifdef __cplusplus
}
#endif
