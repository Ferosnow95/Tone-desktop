#include "tone.h"

#include <algorithm>
#include <filesystem>
#include <string>
#include <system_error>

#include "DfxDsp.h"
#include "engine.h"

namespace {

bool Empty(const wchar_t* s)
{
    return s == nullptr || s[0] == L'\0';
}

void CopyOut(const std::wstring& value, wchar_t* out, int32_t capacity)
{
    if (out == nullptr || capacity <= 0) {
        return;
    }
    const size_t n = std::min<size_t>(value.size(), static_cast<size_t>(capacity) - 1);
    value.copy(out, n);
    out[n] = L'\0';
}

// A preset name becomes a file name, so it must not hold path characters.
bool ValidPresetName(const std::wstring& name)
{
    return !name.empty() && name.find_first_of(L"\\/:*?\"<>|") == std::wstring::npos;
}

}  // namespace

extern "C" {

int32_t tone_load_preset(const wchar_t* path)
{
    if (Empty(path)) {
        return TONE_ERR_INVALID_ARG;
    }
    if (!std::filesystem::is_regular_file(path)) {
        return TONE_ERR_IO;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        if (dsp.loadPreset(path) != 0) {
            return TONE_ERR_DSP;
        }
        dsp.powerOn(false);  // DfxDsp stays a pass-through, see engine.cpp
        dsp.eqOn(false);
        tone::SyncEq(dsp);
        return TONE_OK;
    });
}

int32_t tone_save_preset(const wchar_t* name, const wchar_t* dir)
{
    if (Empty(name) || Empty(dir) || !ValidPresetName(name)) {
        return TONE_ERR_INVALID_ARG;
    }
    std::error_code ec;
    std::filesystem::create_directories(dir, ec);
    if (ec) {
        return TONE_ERR_IO;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        return dsp.savePreset(name, dir) == 0 ? TONE_OK : TONE_ERR_DSP;
    });
}

int32_t tone_export_preset(const wchar_t* source_path, const wchar_t* name, const wchar_t* dir)
{
    if (Empty(source_path) || Empty(name) || Empty(dir) || !ValidPresetName(name)) {
        return TONE_ERR_INVALID_ARG;
    }
    std::error_code ec;
    std::filesystem::create_directories(dir, ec);
    if (ec) {
        return TONE_ERR_IO;
    }
    if (!std::filesystem::is_regular_file(source_path)) {
        return TONE_ERR_IO;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        return dsp.exportPreset(source_path, name, dir) == 0 ? TONE_OK : TONE_ERR_DSP;
    });
}

int32_t tone_get_preset_name(const wchar_t* path, wchar_t* name_out, int32_t name_capacity)
{
    if (Empty(path) || name_out == nullptr || name_capacity <= 0) {
        return TONE_ERR_INVALID_ARG;
    }
    if (!std::filesystem::is_regular_file(path)) {
        return TONE_ERR_IO;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        DfxPreset info = dsp.getPresetInfo(path);
        if (info.name.empty()) {
            return TONE_ERR_DSP;
        }
        CopyOut(info.name, name_out, name_capacity);
        return TONE_OK;
    });
}

int32_t tone_import_preset(const wchar_t* file, const wchar_t* presets_dir,
                           wchar_t* name_out, int32_t name_capacity)
{
    if (Empty(file) || Empty(presets_dir)) {
        return TONE_ERR_INVALID_ARG;
    }
    if (!std::filesystem::is_regular_file(file)) {
        return TONE_ERR_IO;
    }
    std::wstring name;
    int32_t status = tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        name = dsp.getPresetInfo(file).name;
        return TONE_OK;
    });
    if (status != TONE_OK) {
        return status;
    }
    if (!ValidPresetName(name)) {
        return TONE_ERR_DSP;
    }

    namespace fs = std::filesystem;
    std::error_code ec;
    fs::create_directories(presets_dir, ec);
    if (ec) {
        return TONE_ERR_IO;
    }
    fs::copy_file(file, fs::path(presets_dir) / (name + L".fac"), fs::copy_options::overwrite_existing, ec);
    if (ec) {
        return TONE_ERR_IO;
    }
    CopyOut(name, name_out, name_capacity);
    return TONE_OK;
}

}
