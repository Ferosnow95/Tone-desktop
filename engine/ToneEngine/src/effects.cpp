#include "tone.h"

#include "DfxDsp.h"
#include "engine.h"

namespace {

bool ValidEffect(int32_t effect)
{
    return effect >= 0 && effect < TONE_EFFECT_COUNT;
}

bool ValidBand(DfxDsp& dsp, int32_t band)
{
    return band >= 0 && band < dsp.getNumEqBands();
}

}  // namespace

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
        return TONE_OK;
    });
}


int32_t tone_get_spectrum(float* values, int32_t count, int32_t* written)
{
    if (values == nullptr || count < 0) {
        return TONE_ERR_INVALID_ARG;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        float bands[TONE_SPECTRUM_BANDS] = {};
        const bool on = dsp.isPowerOn();
        if (on) {
            dsp.getSpectrumBandValues(bands, TONE_SPECTRUM_BANDS);
        }
        const int32_t n = count < TONE_SPECTRUM_BANDS ? count : TONE_SPECTRUM_BANDS;
        for (int32_t i = 0; i < n; i++) {
            values[i] = on ? bands[i] : 0.01f;
        }
        if (written != nullptr) {
            *written = n;
        }
        return TONE_OK;
    });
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
