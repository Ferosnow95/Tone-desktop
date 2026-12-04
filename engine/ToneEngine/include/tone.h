// Tone engine: flat C API consumed by the Tone app through P/Invoke.
#pragma once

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

#ifdef __cplusplus
}
#endif
