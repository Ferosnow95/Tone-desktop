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

#ifdef __cplusplus
}
#endif
