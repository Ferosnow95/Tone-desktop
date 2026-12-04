#include "tone.h"

#include <chrono>
#include <condition_variable>
#include <deque>
#include <future>
#include <mutex>
#include <thread>

#include "AudioPassthru.h"
#include "DfxDsp.h"
#include "engine.h"

namespace {

// All AudioPassthru calls (init, processTimer, restore) happen on one worker
// thread, because the passthru code initialises COM on the calling thread.
struct Engine {
    std::mutex mutex;
    std::condition_variable cv;
    std::thread worker;
    DfxDsp* dsp = nullptr;  // owned by the worker thread
    bool running = false;
    bool stop = false;
    bool power = false;
    bool restore_pending = false;
    std::deque<std::pair<tone::WorkerTask, std::promise<int32_t>>> tasks;
};

Engine g_engine;
std::mutex g_lifecycle;  // serialises tone_init / tone_shutdown

void WorkerMain(std::promise<int32_t> started)
{
    DfxDsp dsp;            // declared first so it outlives the passthru
    AudioPassthru passthru;

    if (passthru.init() != 0) {
        started.set_value(TONE_ERR_INIT_FAILED);
        return;
    }
    passthru.setDspProcessingModule(&dsp);

    std::unique_lock<std::mutex> lock(g_engine.mutex);
    g_engine.dsp = &dsp;
    g_engine.running = true;
    started.set_value(TONE_OK);

    while (!g_engine.stop) {
        g_engine.cv.wait_for(lock, std::chrono::milliseconds(100),
                             [] { return g_engine.stop || g_engine.restore_pending || !g_engine.tasks.empty(); });
        if (g_engine.stop) {
            break;
        }
        while (!g_engine.tasks.empty()) {
            auto item = std::move(g_engine.tasks.front());
            g_engine.tasks.pop_front();
            int32_t result = TONE_ERR_DSP;
            try {
                result = item.first(passthru, dsp, g_engine.power);
            } catch (...) {
            }
            item.second.set_value(result);
        }
        if (g_engine.restore_pending) {
            g_engine.restore_pending = false;
            passthru.restoreDefaultPlaybackDevice();
        }
        if (g_engine.power) {
            passthru.processTimer();
        }
    }

    dsp.powerOn(false);
    g_engine.power = false;
    g_engine.dsp = nullptr;
    g_engine.running = false;
    for (auto& item : g_engine.tasks) {
        item.second.set_value(TONE_ERR_NOT_INITIALIZED);
    }
    g_engine.tasks.clear();
    passthru.restoreDefaultPlaybackDevice();
}

}  // namespace

namespace tone {

int32_t RunOnWorker(WorkerTask task)
{
    std::future<int32_t> result;
    {
        std::lock_guard<std::mutex> lock(g_engine.mutex);
        if (!g_engine.running || g_engine.stop) {
            return TONE_ERR_NOT_INITIALIZED;
        }
        std::promise<int32_t> promise;
        result = promise.get_future();
        g_engine.tasks.emplace_back(std::move(task), std::move(promise));
    }
    g_engine.cv.notify_all();
    return result.get();
}

}  // namespace tone

namespace tone::detail {
std::mutex& Lock() { return g_engine.mutex; }
DfxDsp* Dsp() { return g_engine.dsp; }
}  // namespace tone::detail

extern "C" {

int32_t tone_init(void)
{
    std::lock_guard<std::mutex> lifecycle(g_lifecycle);
    if (g_engine.worker.joinable()) {
        return TONE_OK;
    }

    g_engine.stop = false;
    g_engine.power = false;
    g_engine.restore_pending = false;

    std::promise<int32_t> started;
    std::future<int32_t> result = started.get_future();
    g_engine.worker = std::thread(WorkerMain, std::move(started));

    int32_t status = result.get();
    if (status != TONE_OK) {
        g_engine.worker.join();
    }
    return status;
}

void tone_shutdown(void)
{
    std::lock_guard<std::mutex> lifecycle(g_lifecycle);
    if (!g_engine.worker.joinable()) {
        return;
    }
    {
        std::lock_guard<std::mutex> lock(g_engine.mutex);
        g_engine.stop = true;
    }
    g_engine.cv.notify_all();
    g_engine.worker.join();
}

int32_t tone_set_power(int32_t on)
{
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        dsp.powerOn(on != 0);
        g_engine.power = (on != 0);
        if (on == 0) {
            g_engine.restore_pending = true;
        }
        g_engine.cv.notify_all();
        return TONE_OK;
    });
}

int32_t tone_get_power(int32_t* on)
{
    if (on == nullptr) {
        return TONE_ERR_INVALID_ARG;
    }
    return tone::WithDsp([&](DfxDsp& dsp) -> int32_t {
        *on = dsp.isPowerOn() ? 1 : 0;
        return TONE_OK;
    });
}

}
