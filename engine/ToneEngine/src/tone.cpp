#include "tone.h"

extern "C" {

int32_t tone_api_version(void)
{
    return TONE_API_VERSION;
}

const char* tone_version(void)
{
    return "0.1.0";
}

}
