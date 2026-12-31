// The tone_chain_* exports: the app's control surface for the chain and the engine in it.
#include "tone.h"
#include "engine.h"

#include <cmath>

using tone::Chain;
using tone::JdspApi;

namespace {

int32_t Result(int32_t ok) { return ok ? TONE_OK : TONE_ERR_DSP; }

template <typename Fn>
int32_t WithChain(Fn&& fn)
{
    Chain* chain = tone::EngineChain();
    return chain ? fn(*chain) : TONE_ERR_NOT_INITIALIZED;
}

template <typename Fn>
int32_t WithEngine(Fn&& fn)
{
    return WithChain([&](Chain& chain) -> int32_t { return chain.WithEngine(TONE_ERR_NOT_INITIALIZED, fn); });
}

}  // namespace

extern "C" {

int32_t tone_chain_status(ToneChainStatus* status)
{
    if (!status) return TONE_ERR_INVALID_ARG;
    return WithChain([&](Chain& chain) -> int32_t {
        const tone::ChainStatus s = chain.Status();
        *status = {s.generation, s.rate, s.channels, s.engine_ready, static_cast<int32_t>(s.engine_error), s.invalid,
                   static_cast<int32_t>(s.missed_blocks), s.load_percent, s.delay_frames, s.compander_frames};
        return TONE_OK;
    });
}

int32_t tone_chain_set_gain(float left_db, float right_db)
{
    if (!std::isfinite(left_db) || !std::isfinite(right_db) || left_db > 40 || right_db > 40) return TONE_ERR_INVALID_ARG;
    return WithChain([&](Chain& chain) -> int32_t {
        chain.SetGain(left_db, right_db);
        return TONE_OK;
    });
}

int32_t tone_chain_set_filters(const double* left, int32_t left_count, const double* right, int32_t right_count)
{
    return WithChain([&](Chain& chain) -> int32_t {
        return chain.SetFilters(left, left_count, right, right_count) ? TONE_OK : TONE_ERR_INVALID_ARG;
    });
}

int32_t tone_chain_gate(int32_t on, int32_t timeout_ms, int32_t* acked)
{
    return WithChain([&](Chain& chain) -> int32_t {
        const bool ok = chain.Gate(on != 0, timeout_ms);
        if (acked) *acked = ok;
        return TONE_OK;
    });
}

int32_t tone_chain_compare(int32_t on)
{
    return WithChain([&](Chain& chain) -> int32_t {
        chain.Compare(on != 0);
        return TONE_OK;
    });
}

int32_t tone_chain_take_peaks(float* out6)
{
    if (!out6) return TONE_ERR_INVALID_ARG;
    return WithChain([&](Chain& chain) -> int32_t {
        chain.TakePeaks(out6);
        return TONE_OK;
    });
}

int32_t tone_chain_limiter_reduction(float* db)
{
    if (!db) return TONE_ERR_INVALID_ARG;
    return WithChain([&](Chain& chain) -> int32_t {
        *db = chain.LimiterReductionDb();
        return TONE_OK;
    });
}

int32_t tone_chain_read_tap(float* out, int32_t frames, int32_t* written)
{
    if (!out || frames < 0) return TONE_ERR_INVALID_ARG;
    return WithChain([&](Chain& chain) -> int32_t {
        const int n = chain.ReadTap(out, frames);
        if (written) *written = n;
        return TONE_OK;
    });
}

int32_t tone_chain_set_limiter(float threshold_db, float release_ms)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) { return Result(a.set_limiter(e, threshold_db, release_ms)); });
}

int32_t tone_chain_set_limiter_true_peak(int32_t enable)
{
    return WithChain([&](Chain& chain) -> int32_t { return Result(chain.SetTruePeak(enable != 0)); });
}

int32_t tone_chain_set_post_gain(float gain_db)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) { return Result(a.set_post_gain(e, gain_db)); });
}

int32_t tone_chain_set_graphic_eq(int32_t enable, const char* graphic_eq_utf8)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) { return Result(a.set_graphic_eq(e, enable, graphic_eq_utf8)); });
}

int32_t tone_chain_set_convolver(int32_t enable, const float* impulse_response, int32_t length, int32_t channels, int32_t frames)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) {
        return Result(a.set_convolver(e, enable, impulse_response, length, channels, frames));
    });
}

int32_t tone_chain_load_hrtf_blobs(const uint8_t* short_flac, size_t short_length, const uint8_t* long_flac, size_t long_length)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp*) {
        return Result(a.load_hrtf_blobs(short_flac, short_length, long_flac, long_length));
    });
}

int32_t tone_chain_set_crossfeed(int32_t enable, int32_t mode, int32_t custom_fcut, int32_t custom_feed)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) {
        return Result(a.set_crossfeed(e, enable, mode, custom_fcut, custom_feed));
    });
}

int32_t tone_chain_set_reverb(int32_t enable, int32_t preset)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) { return Result(a.set_reverb(e, enable, preset)); });
}

int32_t tone_chain_set_stereo_enhancement(int32_t enable, float level)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) { return Result(a.set_stereo_enhancement(e, enable, level)); });
}

int32_t tone_chain_set_vdc(int32_t enable, const char* vdc_contents_utf8)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) { return Result(a.set_vdc(e, enable, vdc_contents_utf8)); });
}

int32_t tone_chain_set_compander(int32_t enable, float time_constant, int32_t granularity, int32_t tf_resolution,
                                 const double* bands, int32_t count)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) {
        return Result(a.set_compander(e, enable, time_constant, granularity, tf_resolution, bands, count));
    });
}

int32_t tone_chain_set_vacuum_tube(int32_t enable, float level_db)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) { return Result(a.set_vacuum_tube(e, enable, level_db)); });
}

int32_t tone_chain_set_virtual_bass(int32_t enable, float strength, float cutoff_hz)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) { return Result(a.set_virtual_bass(e, enable, strength, cutoff_hz)); });
}

int32_t tone_chain_set_dynamic_loudness(int32_t enable, double reference_spl, double strength)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) {
        return Result(a.set_dynamic_loudness(e, enable, reference_spl, strength));
    });
}

int32_t tone_chain_set_dynamic_loudness_volume_attenuation(double attenuation_db)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) {
        a.set_dynamic_loudness_volume_attenuation(e, attenuation_db);
        return TONE_OK;
    });
}

int32_t tone_chain_set_ear_safety(int32_t enable, int32_t auto_guard, int32_t spike_guard, double max_spl_db, double ceiling_dba)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) {
        return Result(a.set_ear_safety(e, enable, auto_guard, spike_guard, max_spl_db, ceiling_dba));
    });
}

int32_t tone_chain_set_ear_safety_volume(double volume_db)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) {
        a.set_ear_safety_volume(e, volume_db);
        return TONE_OK;
    });
}

int32_t tone_chain_set_ear_safety_speaker_paused(int32_t paused)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) {
        a.set_ear_safety_speaker_paused(e, paused);
        return TONE_OK;
    });
}

int32_t tone_chain_get_ear_safety(float* estimated_dba, float* reduction_db)
{
    if (!estimated_dba || !reduction_db) return TONE_ERR_INVALID_ARG;
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) {
        *estimated_dba = a.get_ear_safety_estimated_dba(e);
        *reduction_db = a.get_ear_safety_reduction_db(e);
        return TONE_OK;
    });
}

int32_t tone_chain_set_liveprog(int32_t slot, int32_t enable, const char* script_utf8, int32_t* result_code,
                                char* error_text, int32_t error_capacity)
{
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) {
        return Result(a.set_liveprog(e, slot, enable, script_utf8, result_code, error_text, error_capacity));
    });
}

int32_t tone_chain_take_liveprog_invalid(int32_t slot, int32_t* invalid)
{
    if (!invalid) return TONE_ERR_INVALID_ARG;
    return WithEngine([&](const JdspApi& a, ToneJdsp* e) {
        *invalid = a.take_liveprog_invalid(e, slot);
        return TONE_OK;
    });
}

int32_t tone_chain_set_session_reverb(const tone_reverb* params, int32_t on)
{
    return WithChain([&](Chain& chain) -> int32_t {
        return chain.SetSessionReverb(params, on != 0) ? TONE_OK : TONE_ERR_NOT_INITIALIZED;
    });
}

int32_t tone_chain_set_session_virtualizer(int32_t on, int32_t strength)
{
    return WithChain([&](Chain& chain) -> int32_t {
        return chain.SetSessionVirtualizer(on != 0, strength) ? TONE_OK : TONE_ERR_NOT_INITIALIZED;
    });
}

int32_t tone_chain_set_session_loudness(int32_t on, int32_t gain_mb)
{
    return WithChain([&](Chain& chain) -> int32_t {
        return chain.SetSessionLoudness(on != 0, gain_mb) ? TONE_OK : TONE_ERR_NOT_INITIALIZED;
    });
}

int32_t tone_chain_set_session_dynamics(const tone_dynamics* params, int32_t on)
{
    return WithChain([&](Chain& chain) -> int32_t {
        return chain.SetSessionDynamics(params, on != 0) ? TONE_OK : TONE_ERR_NOT_INITIALIZED;
    });
}

int32_t tone_chain_test_create(void)
{
    tone::CreateChain();
    return tone::EngineChain() ? TONE_OK : TONE_ERR_INIT_FAILED;
}

int32_t tone_chain_test_process(float* samples, int32_t frames, int32_t channels, int32_t rate)
{
    if (!samples || frames <= 0 || channels <= 0 || rate < 8000 || rate > 384000) return TONE_ERR_INVALID_ARG;
    tone::PostProcessFn()(samples, frames, channels, rate, nullptr);
    return TONE_OK;
}

int32_t tone_chain_read_impulse_response(const char* path_utf8, int32_t target_rate, int32_t* info4, int32_t conv_mode,
                                         const int32_t* advanced6, float** data)
{
    if (!data) return TONE_ERR_INVALID_ARG;
    return WithChain([&](Chain& chain) -> int32_t {
        const JdspApi* a = chain.Api();
        if (!a) return TONE_ERR_NOT_INITIALIZED;
        *data = a->read_impulse_response(path_utf8, target_rate, info4, conv_mode, advanced6);
        return *data ? TONE_OK : TONE_ERR_IO;
    });
}

int32_t tone_chain_free_buffer(float* buffer)
{
    return WithChain([&](Chain& chain) -> int32_t {
        const JdspApi* a = chain.Api();
        if (!a) return TONE_ERR_NOT_INITIALIZED;
        a->free_buffer(buffer);
        return TONE_OK;
    });
}

}
