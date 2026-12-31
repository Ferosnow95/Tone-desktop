#include "tone.h"

#include "DfxDsp.h"
#include "engine.h"
#include "chain/graphic_eq.h"
#include "chain/spectrum.h"

#include <algorithm>
#include <vector>

namespace {

bool ValidEffect(int32_t effect)
{
    return effect >= 0 && effect < TONE_EFFECT_COUNT;
}

bool ValidBand(DfxDsp& dsp, int32_t band)
{
    return band >= 0 && band < dsp.getNumEqBands();
}

// Output gain and balance as last set; balance attenuates one side (negative is towards the left), as in DfxDsp.
// Guarded by the engine lock.
float g_master_db = 0;
float g_balance_db = 0;

void ApplyGain()
{
    tone::SetEngineGain(g_master_db - std::max(g_balance_db, 0.0f), g_master_db + std::min(g_balance_db, 0.0f));
}

}  // namespace

namespace tone {

void SyncEq(DfxDsp& dsp)
{
    const int count = dsp.getNumEqBands();
    std::vector<float> hz, db;
    for (int band = 0; band < count; band++) {
        hz.push_back(dsp.getEqBandFrequency(band));
        db.push_back(dsp.getEqBandBoostCut(band));
    }
    SetEngineEq(GraphicEqText(hz.data(), db.data(), count));
}

}  // namespace tone

extern "C" {

int32_t tone_get_effect(int32_t effect, float* value)
{
    if (value == nullptr || !ValidEffect(effect)) {
        return TONE_ERR_INVALID_ARG;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        *value = dsp.getEffectValue(static_cast<DfxDsp::Effect>(effect));
        return TONE_OK;
    });
}

int32_t tone_set_effect(int32_t effect, float value)
{
    if (!ValidEffect(effect) || !(value >= 0.0f && value <= 10.0f)) {
        return TONE_ERR_INVALID_ARG;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        dsp.setEffectValue(static_cast<DfxDsp::Effect>(effect), value);
        return TONE_OK;
    });
}

int32_t tone_get_eq_band_count(int32_t* count)
{
    if (count == nullptr) {
        return TONE_ERR_INVALID_ARG;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        *count = dsp.getNumEqBands();
        return TONE_OK;
    });
}

int32_t tone_set_eq_band_count(int32_t count)
{
    if (count <= 0) {
        return TONE_ERR_INVALID_ARG;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        dsp.setNumBands(count);
        tone::SyncEq(dsp);
        return TONE_OK;
    });
}

int32_t tone_get_eq_band_frequency(int32_t band, float* hz)
{
    if (hz == nullptr) {
        return TONE_ERR_INVALID_ARG;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        if (!ValidBand(dsp, band)) {
            return TONE_ERR_INVALID_ARG;
        }
        *hz = dsp.getEqBandFrequency(band);
        return TONE_OK;
    });
}

int32_t tone_set_eq_band_frequency(int32_t band, float hz)
{
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        if (!ValidBand(dsp, band)) {
            return TONE_ERR_INVALID_ARG;
        }
        float min_hz = 0.0f;
        float max_hz = 0.0f;
        dsp.getEqBandFrequencyRange(band, &min_hz, &max_hz);
        if (hz < min_hz || hz > max_hz) {
            return TONE_ERR_INVALID_ARG;
        }
        dsp.setEqBandFrequency(band, hz);
        tone::SyncEq(dsp);
        return TONE_OK;
    });
}

int32_t tone_get_eq_band_frequency_range(int32_t band, float* min_hz, float* max_hz)
{
    if (min_hz == nullptr || max_hz == nullptr) {
        return TONE_ERR_INVALID_ARG;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        if (!ValidBand(dsp, band)) {
            return TONE_ERR_INVALID_ARG;
        }
        dsp.getEqBandFrequencyRange(band, min_hz, max_hz);
        return TONE_OK;
    });
}

int32_t tone_get_eq_band_gain(int32_t band, float* db)
{
    if (db == nullptr) {
        return TONE_ERR_INVALID_ARG;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        if (!ValidBand(dsp, band)) {
            return TONE_ERR_INVALID_ARG;
        }
        *db = dsp.getEqBandBoostCut(band);
        return TONE_OK;
    });
}

int32_t tone_set_eq_band_gain(int32_t band, float db)
{
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        if (!ValidBand(dsp, band)) {
            return TONE_ERR_INVALID_ARG;
        }
        dsp.setEqBandBoostCut(band, db);
        tone::SyncEq(dsp);
        return TONE_OK;
    });
}


int32_t tone_get_spectrum(float* values, int32_t count, int32_t* written)
{
    if (values == nullptr || count < 0) {
        return TONE_ERR_INVALID_ARG;
    }
    tone::Chain* chain = tone::EngineChain();
    if (chain == nullptr) {
        return TONE_ERR_NOT_INITIALIZED;
    }
    float bands[TONE_SPECTRUM_BANDS];
    std::fill(bands, bands + TONE_SPECTRUM_BANDS, 0.01f);
    // worked out here, on the caller's thread, from what the chain last put out
    if (chain->Powered() && chain->Active()) {
        std::vector<float> tap(tone::kSpectrumFrames * 2);
        const int frames = chain->ReadTap(tap.data(), tone::kSpectrumFrames);
        tone::SpectrumBands(tap.data(), frames, chain->Status().rate, bands);
    }
    const int32_t n = count < TONE_SPECTRUM_BANDS ? count : TONE_SPECTRUM_BANDS;
    for (int32_t i = 0; i < n; i++) {
        values[i] = bands[i];
    }
    if (written != nullptr) {
        *written = n;
    }
    return TONE_OK;
}


int32_t tone_get_master_gain(float* db)
{
    if (db == nullptr) {
        return TONE_ERR_INVALID_ARG;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        *db = dsp.getMasterGain();
        return TONE_OK;
    });
}

int32_t tone_set_master_gain(float db)
{
    if (!(db >= -24.0f && db <= 12.0f)) {
        return TONE_ERR_INVALID_ARG;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        dsp.setMasterGain(db);
        g_master_db = db;
        ApplyGain();
        return TONE_OK;
    });
}

int32_t tone_set_balance(float db)
{
    if (!(db >= -12.0f && db <= 12.0f)) {
        return TONE_ERR_INVALID_ARG;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        dsp.setBalance(db);
        g_balance_db = db;
        ApplyGain();
        return TONE_OK;
    });
}

int32_t tone_set_filter_q(float multiplier)
{
    if (!(multiplier > 0.1f && multiplier <= 4.0f)) {
        return TONE_ERR_INVALID_ARG;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        dsp.setFilterQ(multiplier);
        return TONE_OK;
    });
}

}
