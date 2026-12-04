#ifndef NOMINMAX
#define NOMINMAX
#endif

#include "tone.h"

#include <algorithm>
#include <filesystem>
#include <fstream>
#include <mutex>
#include <sstream>
#include <string>
#include <vector>

#include "AudioPassthru.h"
#include "engine.h"

namespace {

// One remembered output device. Priority is the position in g_devices.
struct Known {
    std::wstring id;
    std::wstring name;
    std::wstring form_factor;
    bool excluded = false;
    bool connected = false;
    bool is_default = false;
    bool is_output = false;
};

std::mutex g_mutex;  // guards everything below; never held while taking the engine lock
std::vector<Known> g_devices;
bool g_loaded = false;
bool g_prioritize_new = false;

std::filesystem::path StorePath()
{
    wchar_t buffer[MAX_PATH] = {};
    DWORD n = GetEnvironmentVariableW(L"LOCALAPPDATA", buffer, MAX_PATH);
    std::filesystem::path base = (n > 0 && n < MAX_PATH) ? std::filesystem::path(buffer)
                                                         : std::filesystem::temp_directory_path();
    return base / L"Tone" / L"devices.txt";
}

std::string ToUtf8(const std::wstring& w)
{
    if (w.empty()) {
        return {};
    }
    int n = WideCharToMultiByte(CP_UTF8, 0, w.data(), static_cast<int>(w.size()), nullptr, 0, nullptr, nullptr);
    std::string s(static_cast<size_t>(n), '\0');
    WideCharToMultiByte(CP_UTF8, 0, w.data(), static_cast<int>(w.size()), s.data(), n, nullptr, nullptr);
    return s;
}

std::wstring FromUtf8(const std::string& s)
{
    if (s.empty()) {
        return {};
    }
    int n = MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), nullptr, 0);
    std::wstring w(static_cast<size_t>(n), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), w.data(), n);
    return w;
}

std::string Clean(const std::wstring& w)
{
    std::string s = ToUtf8(w);
    for (char& c : s) {
        if (c == '\t' || c == '\n' || c == '\r') {
            c = ' ';
        }
    }
    return s;
}

std::vector<std::string> SplitTabs(const std::string& line)
{
    std::vector<std::string> parts;
    std::string current;
    for (char c : line) {
        if (c == '\t') {
            parts.push_back(current);
            current.clear();
        } else {
            current.push_back(c);
        }
    }
    parts.push_back(current);
    return parts;
}

// File format (UTF-8, one record per line):
//   tone-devices 1
//   prioritize_new<TAB>0|1
//   device<TAB>excluded 0|1<TAB>name<TAB>id<TAB>form factor
// Returns false when there is no file yet.
bool LoadLocked()
{
    g_loaded = true;
    std::ifstream in(StorePath(), std::ios::binary);
    if (!in) {
        return false;
    }
    std::string line;
    while (std::getline(in, line)) {
        if (!line.empty() && line.back() == '\r') {
            line.pop_back();
        }
        auto parts = SplitTabs(line);
        if (parts.size() == 2 && parts[0] == "prioritize_new") {
            g_prioritize_new = parts[1] == "1";
        } else if (parts.size() >= 4 && parts[0] == "device" && !parts[2].empty()) {
            Known k;
            k.excluded = parts[1] == "1";
            k.name = FromUtf8(parts[2]);
            k.id = FromUtf8(parts[3]);
            if (parts.size() > 4) {
                k.form_factor = FromUtf8(parts[4]);
            }
            g_devices.push_back(std::move(k));
        }
    }
    return true;
}

void SaveLocked()
{
    std::error_code ec;
    auto path = StorePath();
    std::filesystem::create_directories(path.parent_path(), ec);
    std::ofstream out(path, std::ios::binary | std::ios::trunc);
    if (!out) {
        return;
    }
    out << "tone-devices 1\n";
    out << "prioritize_new\t" << (g_prioritize_new ? 1 : 0) << "\n";
    for (const Known& k : g_devices) {
        out << "device\t" << (k.excluded ? 1 : 0) << "\t" << Clean(k.name) << "\t" << Clean(k.id) << "\t"
            << Clean(k.form_factor) << "\n";
    }
}

Known* FindById(const std::wstring& id)
{
    for (Known& k : g_devices) {
        if (k.id == id) {
            return &k;
        }
    }
    return nullptr;
}

// Merges the system's devices into the remembered list. New devices follow the
// same rule as FxSound's DeviceConfig: bottom of the list, or top when
// "prioritize new" is on. On first run the default/current device and active
// devices come first.
void MergeLocked(const std::vector<SoundDevice>& system_devices)
{
    const bool had_file = g_loaded ? !g_devices.empty() : LoadLocked();
    const bool first_run = !had_file && g_devices.empty();
    bool changed = false;

    for (Known& k : g_devices) {
        k.connected = k.is_default = k.is_output = false;
    }

    std::vector<Known> added;
    std::vector<const SoundDevice*> order;
    for (const SoundDevice& d : system_devices) {
        if (!d.isRealDevice) {
            continue;
        }
        order.push_back(&d);
    }
    if (first_run) {
        std::stable_sort(order.begin(), order.end(), [](const SoundDevice* a, const SoundDevice* b) {
            return a->isActive > b->isActive;
        });
        std::stable_sort(order.begin(), order.end(), [](const SoundDevice* a, const SoundDevice* b) {
            return (a->isDefaultDevice || a->isTargetedRealPlaybackDevice) >
                   (b->isDefaultDevice || b->isTargetedRealPlaybackDevice);
        });
    }

    for (const SoundDevice* d : order) {
        auto it = std::find_if(g_devices.begin(), g_devices.end(),
                               [&](const Known& k) { return k.name == d->deviceFriendlyName; });
        Known* k = nullptr;
        if (it != g_devices.end()) {
            k = &*it;
            if (k->id != d->pwszID || k->form_factor != d->deviceFormFactor) {
                k->id = d->pwszID;
                k->form_factor = d->deviceFormFactor;
                changed = true;
            }
        } else {
            Known fresh;
            fresh.id = d->pwszID;
            fresh.name = d->deviceFriendlyName;
            fresh.form_factor = d->deviceFormFactor;
            fresh.connected = d->isActive;
            fresh.is_default = d->isDefaultDevice;
            fresh.is_output = d->isTargetedRealPlaybackDevice;
            if (g_prioritize_new && !first_run) {
                g_devices.insert(g_devices.begin(), fresh);
            } else {
                g_devices.push_back(fresh);
            }
            changed = true;
            continue;
        }
        k->connected = d->isActive;
        k->is_default = d->isDefaultDevice;
        k->is_output = d->isTargetedRealPlaybackDevice;
    }

    if (changed) {
        SaveLocked();
    }
}

// Mirrors FxController::setOutput: skip the switch when the device is already
// the target (power on) or the system default (power off).
void ApplyOutput(AudioPassthru& passthru, SoundDevice& device, bool power)
{
    if (power ? device.isTargetedRealPlaybackDevice : device.isDefaultDevice) {
        return;
    }
    passthru.setAsPlaybackDevice(device);
}

SoundDevice* FindSystemDevice(std::vector<SoundDevice>& devices, const std::wstring& id)
{
    for (SoundDevice& d : devices) {
        if (d.isRealDevice && d.isActive && d.pwszID == id) {
            return &d;
        }
    }
    return nullptr;
}

bool Empty(const wchar_t* s)
{
    return s == nullptr || s[0] == L'\0';
}

}  // namespace

extern "C" {

int32_t tone_refresh_devices(int32_t* count)
{
    if (count == nullptr) {
        return TONE_ERR_INVALID_ARG;
    }
    return tone::RunOnWorker([&](AudioPassthru& passthru, DfxDsp&, bool) -> int32_t {
        std::vector<SoundDevice> system_devices = passthru.getSoundDevices(false);
        std::lock_guard<std::mutex> lock(g_mutex);
        MergeLocked(system_devices);
        *count = static_cast<int32_t>(g_devices.size());
        return TONE_OK;
    });
}

int32_t tone_get_device_text(int32_t index, int32_t field, wchar_t* out, int32_t capacity)
{
    if (out == nullptr || capacity <= 0 || field < TONE_DEVICE_ID || field > TONE_DEVICE_FORM_FACTOR) {
        return TONE_ERR_INVALID_ARG;
    }
    std::lock_guard<std::mutex> lock(g_mutex);
    if (index < 0 || index >= static_cast<int32_t>(g_devices.size())) {
        return TONE_ERR_INVALID_ARG;
    }
    const Known& k = g_devices[static_cast<size_t>(index)];
    const std::wstring& value = field == TONE_DEVICE_ID ? k.id : field == TONE_DEVICE_NAME ? k.name : k.form_factor;
    const size_t n = std::min<size_t>(value.size(), static_cast<size_t>(capacity) - 1);
    value.copy(out, n);
    out[n] = L'\0';
    return TONE_OK;
}

int32_t tone_get_device_flags(int32_t index, int32_t* flags)
{
    if (flags == nullptr) {
        return TONE_ERR_INVALID_ARG;
    }
    std::lock_guard<std::mutex> lock(g_mutex);
    if (index < 0 || index >= static_cast<int32_t>(g_devices.size())) {
        return TONE_ERR_INVALID_ARG;
    }
    const Known& k = g_devices[static_cast<size_t>(index)];
    *flags = (k.connected ? TONE_DEVICE_CONNECTED : 0) | (k.is_default ? TONE_DEVICE_DEFAULT : 0) |
             (k.is_output ? TONE_DEVICE_OUTPUT : 0) | (k.excluded ? TONE_DEVICE_EXCLUDED : 0);
    return TONE_OK;
}

int32_t tone_set_output(const wchar_t* device_id)
{
    if (Empty(device_id)) {
        return TONE_ERR_INVALID_ARG;
    }
    const std::wstring id = device_id;
    return tone::RunOnWorker([&](AudioPassthru& passthru, DfxDsp&, bool power) -> int32_t {
        std::vector<SoundDevice> system_devices = passthru.getSoundDevices(false);
        {
            std::lock_guard<std::mutex> lock(g_mutex);
            MergeLocked(system_devices);
            Known* known = FindById(id);
            if (known != nullptr && known->excluded) {
                return TONE_ERR_EXCLUDED;
            }
        }
        SoundDevice* device = FindSystemDevice(system_devices, id);
        if (device == nullptr) {
            return TONE_ERR_NO_DEVICE;
        }
        ApplyOutput(passthru, *device, power);
        return TONE_OK;
    });
}

int32_t tone_select_preferred_output(void)
{
    return tone::RunOnWorker([&](AudioPassthru& passthru, DfxDsp&, bool power) -> int32_t {
        std::vector<SoundDevice> system_devices = passthru.getSoundDevices(false);
        std::vector<std::wstring> candidates;
        {
            std::lock_guard<std::mutex> lock(g_mutex);
            MergeLocked(system_devices);
            for (const Known& k : g_devices) {
                if (k.connected && !k.excluded) {
                    candidates.push_back(k.id);
                }
            }
        }
        for (const std::wstring& id : candidates) {
            if (SoundDevice* device = FindSystemDevice(system_devices, id)) {
                ApplyOutput(passthru, *device, power);
                return TONE_OK;
            }
        }
        return TONE_ERR_NO_DEVICE;
    });
}

int32_t tone_set_device_excluded(const wchar_t* device_id, int32_t excluded)
{
    if (Empty(device_id)) {
        return TONE_ERR_INVALID_ARG;
    }
    std::lock_guard<std::mutex> lock(g_mutex);
    if (!g_loaded) {
        LoadLocked();
    }
    Known* k = FindById(device_id);
    if (k == nullptr) {
        return TONE_ERR_INVALID_ARG;
    }
    k->excluded = excluded != 0;
    SaveLocked();
    return TONE_OK;
}

int32_t tone_set_device_priority(const wchar_t* device_id, int32_t new_index)
{
    if (Empty(device_id)) {
        return TONE_ERR_INVALID_ARG;
    }
    std::lock_guard<std::mutex> lock(g_mutex);
    if (!g_loaded) {
        LoadLocked();
    }
    Known* k = FindById(device_id);
    if (k == nullptr) {
        return TONE_ERR_INVALID_ARG;
    }
    const auto from = static_cast<size_t>(k - g_devices.data());
    const auto to = static_cast<size_t>(std::clamp<int32_t>(new_index, 0, static_cast<int32_t>(g_devices.size()) - 1));
    if (from < to) {
        std::rotate(g_devices.begin() + from, g_devices.begin() + from + 1, g_devices.begin() + to + 1);
    } else if (to < from) {
        std::rotate(g_devices.begin() + to, g_devices.begin() + from, g_devices.begin() + from + 1);
    }
    SaveLocked();
    return TONE_OK;
}

int32_t tone_set_prioritize_new_devices(int32_t enabled)
{
    std::lock_guard<std::mutex> lock(g_mutex);
    if (!g_loaded) {
        LoadLocked();
    }
    g_prioritize_new = enabled != 0;
    SaveLocked();
    return TONE_OK;
}

int32_t tone_forget_device(const wchar_t* device_id)
{
    if (Empty(device_id)) {
        return TONE_ERR_INVALID_ARG;
    }
    std::lock_guard<std::mutex> lock(g_mutex);
    if (!g_loaded) {
        LoadLocked();
    }
    Known* k = FindById(device_id);
    if (k == nullptr || k->connected) {
        return TONE_ERR_INVALID_ARG;
    }
    g_devices.erase(g_devices.begin() + (k - g_devices.data()));
    SaveLocked();
    return TONE_OK;
}

}
