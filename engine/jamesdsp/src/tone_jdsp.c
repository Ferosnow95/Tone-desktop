/* The behaviour and validation of libjamesdsp-wrapper/JamesDspWrapper.cpp in Tone for Android, without JNI. */
#include <math.h>
#include <stdlib.h>
#include <string.h>

#include "jdsp_header.h"
#include "tone_jdsp.h"

#ifdef _WIN32
static INIT_ONCE g_once = INIT_ONCE_STATIC_INIT;
static CRITICAL_SECTION g_mutex;
static BOOL CALLBACK init_mutex(PINIT_ONCE once, PVOID parameter, PVOID* context)
{
    (void)once; (void)parameter; (void)context;
    InitializeCriticalSection(&g_mutex);
    return TRUE;
}
static void global_lock(void)
{
    InitOnceExecuteOnce(&g_once, init_mutex, NULL, NULL);
    EnterCriticalSection(&g_mutex);
}
static void global_unlock(void) { LeaveCriticalSection(&g_mutex); }
static int try_lock_engine(JamesDSPLib* dsp) { return TryEnterCriticalSection(&dsp->m_in_processing) != 0; }

static void pause_200us(void)
{
    LARGE_INTEGER frequency, start, now;
    QueryPerformanceFrequency(&frequency);
    QueryPerformanceCounter(&start);
    do {
        SwitchToThread();
        QueryPerformanceCounter(&now);
    } while (now.QuadPart - start.QuadPart < frequency.QuadPart / 5000);
}
#else
static pthread_mutex_t g_mutex = PTHREAD_MUTEX_INITIALIZER;
static void global_lock(void) { pthread_mutex_lock(&g_mutex); }
static void global_unlock(void) { pthread_mutex_unlock(&g_mutex); }
static int try_lock_engine(JamesDSPLib* dsp) { return pthread_mutex_trylock(&dsp->m_in_processing) == 0; }
static void pause_200us(void)
{
    const struct timespec pause = { 0, 200000 };
    nanosleep(&pause, NULL);
}
#endif

/* Engines alive, so that the tables shared by all of them are set up once and dropped with the last. */
static int g_engines = 0;

struct ToneJdsp {
    JamesDSPLib* dsp;
};

#define DSP_OR(value)                 \
    if (!self || !self->dsp)          \
        return value;                 \
    JamesDSPLib* dsp = self->dsp;

static void release_globals(void)
{
    global_lock();
    if (--g_engines == 0)
        JamesDSPGlobalMemoryDeallocation();
    global_unlock();
}

ToneJdsp* tone_jdsp_alloc(void)
{
    ToneJdsp* self = (ToneJdsp*)calloc(1, sizeof(ToneJdsp));
    JamesDSPLib* dsp = (JamesDSPLib*)calloc(1, sizeof(JamesDSPLib));
    if (!self || !dsp) {
        free(self);
        free(dsp);
        return NULL;
    }
    global_lock();
    if (g_engines++ == 0)
        JamesDSPGlobalMemoryAllocation();
    global_unlock();
    JamesDSPInit(dsp, 128, 48000);
    if (!JamesDSPGetMutexStatus(dsp)) {
        JamesDSPFree(dsp);
        free(dsp);
        free(self);
        release_globals();
        return NULL;
    }
    self->dsp = dsp;
    return self;
}

void tone_jdsp_free(ToneJdsp* self)
{
    DSP_OR()
    JamesDSPFree(dsp);
    free(dsp);
    free(self);
    release_globals();
}

int32_t tone_jdsp_try_process(ToneJdsp* self, const float* in, float* out, int32_t frames)
{
    DSP_OR(0)
    if (frames <= 0 || !in || !out || !dsp->isMutexSuccess)
        return 0;
    int tries = 0;
    while (!try_lock_engine(dsp)) {
        if (++tries > 30)
            return 0;
        pause_200us();
    }
    dsp->processFloatMultiplexd(dsp, (float*)in, out, (size_t)frames);
    pthread_mutex_unlock(&dsp->m_in_processing);
    return 1;
}

void tone_jdsp_get_pre_limiter_peaks(ToneJdsp* self, float* out2)
{
    DSP_OR()
    if (!out2)
        return;
    out2[0] = dsp->preLimPeakL;
    out2[1] = dsp->preLimPeakR;
    dsp->preLimPeakL = 0.0f;
    dsp->preLimPeakR = 0.0f;
}

float tone_jdsp_get_limiter_gain_reduction_db(ToneJdsp* self)
{
    DSP_OR(0.0f)
    const float env = dsp->limiter.envOverThreshold;
    const float threshold = dsp->limiter.threshold;
    if (env <= threshold || threshold <= 1e-9f)
        return 0.0f;
    const float reduction = threshold / env;
    if (reduction >= 0.9999f)
        return 0.0f;
    return 20.0f * log10f(reduction);
}

void tone_jdsp_set_sampling_rate(ToneJdsp* self, float sample_rate, int32_t force_refresh)
{
    DSP_OR()
    JamesDSPSetSampleRate(dsp, sample_rate, force_refresh != 0);
}

int32_t tone_jdsp_set_limiter(ToneJdsp* self, float threshold_db, float release_ms)
{
    DSP_OR(0)
    JLimiterSetCoefficients(dsp, threshold_db, release_ms);
    return 1;
}

int32_t tone_jdsp_set_limiter_true_peak(ToneJdsp* self, int32_t enable)
{
    DSP_OR(0)
    JLimiterSetTruePeak(dsp, enable ? 1 : 0);
    return 1;
}

int32_t tone_jdsp_set_post_gain(ToneJdsp* self, float gain_db)
{
    DSP_OR(0)
    JamesDSPSetPostGain(dsp, gain_db);
    return 1;
}

/* The parsers take a writable string. */
static char* copy_text(const char* text)
{
    const size_t n = strlen(text) + 1;
    char* copy = (char*)malloc(n);
    if (copy)
        memcpy(copy, text, n);
    return copy;
}

int32_t tone_jdsp_set_graphic_eq(ToneJdsp* self, int32_t enable, const char* graphic_eq)
{
    DSP_OR(0)
    if (!graphic_eq || !*graphic_eq)
        enable = 0;
    if (enable) {
        char* text = copy_text(graphic_eq);
        if (!text)
            return 0;
        ArbitraryResponseEqualizerStringParser(dsp, text);
        free(text);
        ArbitraryResponseEqualizerEnable(dsp, 1);
    } else {
        ArbitraryResponseEqualizerDisable(dsp);
    }
    return 1;
}

int32_t tone_jdsp_set_convolver(ToneJdsp* self, int32_t enable, const float* impulse_response,
                                int32_t length, int32_t channels, int32_t frames)
{
    DSP_OR(0)
    int success = 1;
    if (!impulse_response || length <= 0)
        enable = 0;
    if (enable) {
        if (frames <= 0 || channels <= 0 || (int64_t)frames * channels > length) {
            Convolver1DDisable(dsp);
            return 0;
        }
        Convolver1DDisable(dsp);
        success = Convolver1DLoadImpulseResponse(dsp, (float*)impulse_response, channels, frames, 1);
        Convolver1DEnable(dsp);
    } else {
        Convolver1DDisable(dsp);
    }
    return success > 0;
}

int32_t tone_jdsp_load_hrtf_blobs(const uint8_t* short_flac, size_t short_length,
                                  const uint8_t* long_flac, size_t long_length)
{
    if (!short_flac || !long_flac || !short_length || !long_length)
        return 0;
    JamesDSPSetBlobData(short_flac, short_length, long_flac, long_length);
    return 1;
}

int32_t tone_jdsp_set_crossfeed(ToneJdsp* self, int32_t enable, int32_t mode, int32_t custom_fcut, int32_t custom_feed)
{
    DSP_OR(0)
    jdsp_lock(dsp);
    if (mode == 99) {
        memset(&dsp->advXF.bs2b, 0, sizeof(dsp->advXF.bs2b));
        BS2BInit(&dsp->advXF.bs2b[1], (unsigned int)dsp->fs,
                 ((unsigned int)custom_fcut | ((unsigned int)custom_feed << 16)));
        dsp->advXF.mode = 1;
        dsp->advXF.customBs2b = 1;
    } else {
        CrossfeedChangeMode(dsp, mode);
    }
    if (enable)
        CrossfeedEnable(dsp, 1);
    else
        CrossfeedDisable(dsp);
    jdsp_unlock(dsp);
    return 1;
}

int32_t tone_jdsp_set_reverb(ToneJdsp* self, int32_t enable, int32_t preset)
{
    DSP_OR(0)
    if (enable) {
        Reverb_SetParam(dsp, preset);
        ReverbEnable(dsp);
    } else {
        ReverbDisable(dsp);
    }
    return 1;
}

int32_t tone_jdsp_set_stereo_enhancement(ToneJdsp* self, int32_t enable, float level)
{
    DSP_OR(0)
    StereoEnhancementDisable(dsp);
    StereoEnhancementSetParam(dsp, level / 100.0f);
    if (enable)
        StereoEnhancementEnable(dsp);
    return 1;
}

int32_t tone_jdsp_set_vdc(ToneJdsp* self, int32_t enable, const char* vdc_contents)
{
    DSP_OR(0)
    if (!enable) {
        DDCDisable(dsp);
        return 1;
    }
    char* text = copy_text(vdc_contents ? vdc_contents : "");
    if (!text)
        return 0;
    DDCStringParser(dsp, text);
    free(text);
    if (DDCEnable(dsp, 1) <= 0) {
        DDCDisable(dsp);
        return 0;
    }
    return 1;
}

int32_t tone_jdsp_set_compander(ToneJdsp* self, int32_t enable, float time_constant, int32_t granularity,
                                int32_t tf_resolution, const double* bands, int32_t count)
{
    DSP_OR(0)
    if (!bands) {
        CompressorDisable(dsp);
        return 1;
    }
    if (count != 14)
        return 0;
    if (enable) {
        double copy[14];
        memcpy(copy, bands, sizeof(copy));
        CompressorSetParam(dsp, time_constant, granularity, tf_resolution, 0);
        CompressorSetGain(dsp, copy, copy + 7, 1);
        CompressorEnable(dsp, 1);
    } else {
        CompressorDisable(dsp);
    }
    return 1;
}

int32_t tone_jdsp_set_vacuum_tube(ToneJdsp* self, int32_t enable, float level_db)
{
    DSP_OR(0)
    if (enable) {
        /* enabling resets the gain, so it is set afterwards */
        if (!dsp->tubeEnabled)
            VacuumTubeEnable(dsp);
        VacuumTubeSetGain(dsp, level_db);
    } else {
        VacuumTubeDisable(dsp);
    }
    return 1;
}

int32_t tone_jdsp_set_virtual_bass(ToneJdsp* self, int32_t enable, float strength, float cutoff_hz)
{
    DSP_OR(0)
    VirtualBassSetParams(dsp, strength, cutoff_hz);
    if (enable && strength > 0.001f)
        VirtualBassEnable(dsp);
    else
        VirtualBassDisable(dsp);
    return 1;
}

int32_t tone_jdsp_set_dynamic_loudness(ToneJdsp* self, int32_t enable, double reference_spl, double strength)
{
    DSP_OR(0)
    DynamicLoudnessSetParams(dsp, reference_spl, strength);
    if (enable)
        DynamicLoudnessEnable(dsp);
    else
        DynamicLoudnessDisable(dsp);
    return 1;
}

void tone_jdsp_set_dynamic_loudness_volume_attenuation(ToneJdsp* self, double attenuation_db)
{
    DSP_OR()
    DynamicLoudnessSetVolumeAttenuation(dsp, attenuation_db);
}

int32_t tone_jdsp_set_ear_safety(ToneJdsp* self, int32_t enable, int32_t auto_guard, int32_t spike_guard,
                                 double max_spl_db, double ceiling_dba)
{
    DSP_OR(0)
    EarSafetySetParams(dsp, auto_guard ? 1 : 0, spike_guard ? 1 : 0, max_spl_db, ceiling_dba);
    if (enable) {
        if (!dsp->earSafetyEnabled)
            EarSafetyEnable(dsp);
    } else {
        EarSafetyDisable(dsp);
    }
    return 1;
}

void tone_jdsp_set_ear_safety_volume(ToneJdsp* self, double volume_db)
{
    DSP_OR()
    EarSafetySetVolume(dsp, volume_db);
}

void tone_jdsp_set_ear_safety_speaker_paused(ToneJdsp* self, int32_t paused)
{
    DSP_OR()
    EarSafetySetSpeakerPaused(dsp, paused ? 1 : 0);
}

float tone_jdsp_get_ear_safety_estimated_dba(ToneJdsp* self)
{
    DSP_OR(0.0f)
    return dsp->earSafety.currentEstimatedDba;
}

float tone_jdsp_get_ear_safety_reduction_db(ToneJdsp* self)
{
    DSP_OR(0.0f)
    return dsp->earSafety.currentReductionDb;
}

int32_t tone_jdsp_set_liveprog(ToneJdsp* self, int32_t slot, int32_t enable, const char* script,
                               int32_t* result_code, char* error_text, int32_t error_capacity)
{
    if (result_code)
        *result_code = 0;
    if (error_text && error_capacity > 0)
        error_text[0] = 0;
    DSP_OR(0)
    if (slot < 0 || slot >= LIVEPROG_SLOTS)
        return 0;

    LiveProgDisable(dsp, slot);
    if (!enable) {
        /* frees the script's VM */
        LiveProgRelease(dsp, slot);
        return 1;
    }
    if (!script || !*script)
        return 1;

    char* text = copy_text(script);
    if (!text)
        return 0;
    const int code = LiveProgStringParser(dsp, slot, text);
    free(text);
    const char* message = dsp->eel[slot].vm ? NSEEL_code_getcodeerror(dsp->eel[slot].vm) : NULL;
    if (result_code)
        *result_code = code;
    if (message && error_text && error_capacity > 0) {
        strncpy(error_text, message, (size_t)error_capacity - 1);
        error_text[error_capacity - 1] = 0;
    }
    LiveProgEnable(dsp, slot);
    return 1;
}

int32_t tone_jdsp_take_liveprog_invalid(ToneJdsp* self, int32_t slot)
{
    DSP_OR(0)
    if (slot < 0 || slot >= LIVEPROG_SLOTS)
        return 0;
    const int invalid = dsp->eel[slot].invalid != 0;
    dsp->eel[slot].invalid = 0;
    return invalid;
}
