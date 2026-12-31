// Internal engine state shared by the tone_* implementation files.
#pragma once

#include <cstdint>
#include <functional>
#include <mutex>
#include <string>

#include "DfxDsp.h"
#include "chain/chain.h"

class AudioPassthru;

namespace tone {

// Post-processing hook registered with DfxDsp (post.cpp).
DfxDspPostProcessFn PostProcessFn();
void SetPostPower(bool on);
// Creates the chain on first use. It is never destroyed: the audio thread may still be in it, and its own
// thread must not be joined while the DLL unloads.
void CreateChain();
Chain* EngineChain();  // null before CreateChain

// The app's equalizer (graphic EQ text, empty for flat) and output gain with balance, as the chain applies them.
void SetEngineEq(const std::string& graphic_eq);
void SetEngineGain(float left_db, float right_db);
// Hands DfxDsp's equalizer bands to the sound engine. Caller holds the engine lock.
void SyncEq(DfxDsp& dsp);

// Runs a task on the engine worker thread (the thread that owns AudioPassthru
// and its COM apartment) and waits for it. The task runs under the engine lock
// and must not call WithDsp or RunOnWorker. `power` is the current power state.
using WorkerTask = std::function<int32_t(AudioPassthru&, DfxDsp&, bool power)>;
int32_t RunOnWorker(WorkerTask task);

// Runs fn(dsp) under the engine lock. Returns TONE_ERR_NOT_INITIALIZED when the
// engine is not running, otherwise the value fn returns.
template <typename Fn>
int32_t WithDsp(Fn&& fn);

namespace detail {
std::mutex& Lock();
DfxDsp* Dsp();  // null when not initialised; caller must hold Lock()
}  // namespace detail

template <typename Fn>
int32_t WithDsp(Fn&& fn)
{
    std::lock_guard<std::mutex> guard(detail::Lock());
    DfxDsp* dsp = detail::Dsp();
    if (dsp == nullptr) {
        return -1;  // TONE_ERR_NOT_INITIALIZED
    }
    return fn(*dsp);
}

}  // namespace tone
