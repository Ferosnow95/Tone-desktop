#include "tone.h"

#include <chrono>
#include <cstdarg>
#include <cstdio>
#include <type_traits>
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

// Appends a line to %LOCALAPPDATA%\Tone\tone.log, the file the app logs to. Never throws.
// Uses plain Win32 calls only, so it is safe to call from any thread.
void NativeLog(const char* format, ...)
{
    char message[512];
    va_list args;
    va_start(args, format);
    vsnprintf_s(message, sizeof(message), _TRUNCATE, format, args);
    va_end(args);

    wchar_t dir[MAX_PATH];
    DWORD n = GetEnvironmentVariableW(L"LOCALAPPDATA", dir, MAX_PATH);
    if (n == 0 || n >= MAX_PATH - 16) {
        return;
    }
    wcscat_s(dir, L"\\Tone");
    CreateDirectoryW(dir, nullptr);
    wcscat_s(dir, L"\\tone.log");

    HANDLE file = CreateFileW(dir, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS,
                              FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        return;
    }
    SYSTEMTIME t;
    GetLocalTime(&t);
    char line[640];
    int len = _snprintf_s(line, sizeof(line), _TRUNCATE, "%04d-%02d-%02d %02d:%02d:%02d.%03d [engine] %s\r\n", t.wYear,
                          t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond, t.wMilliseconds, message);
    if (len > 0) {
        DWORD written = 0;
        WriteFile(file, line, static_cast<DWORD>(len), &written, nullptr);
    }
    CloseHandle(file);
}

// SEH guard. Deliberately has no C++ objects with destructors (otherwise MSVC reports C2712
// under /EHsc); everything it calls is reached through a plain function pointer.
bool SehRaw(void (*fn)(void*), void* context, unsigned long* code)
{
    __try {
        fn(context);
        return true;
    } __except (*code = GetExceptionCode(), EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

// Runs f() and turns a structured exception (access violation and so on) into `false`.
template <class F>
bool Seh(F&& f, unsigned long* code)
{
    using Fn = std::remove_reference_t<F>;
    return SehRaw([](void* c) { (*static_cast<Fn*>(c))(); }, &f, code);
}

// Returns TONE_OK, or an error after reporting through `started`. Objects are heap-allocated
// so their construction and destruction can also run under the SEH guard.
int32_t RunWorker(std::promise<int32_t>& started, bool& signalled)
{
    unsigned long code = 0;
    DfxDsp* dsp = nullptr;
    AudioPassthru* passthru = nullptr;

    auto cleanup = [&] {
        unsigned long c = 0;
        if (passthru != nullptr && !Seh([&] { delete passthru; }, &c)) {
            NativeLog("exception 0x%08lx while destroying AudioPassthru", c);
        }
        passthru = nullptr;
        if (dsp != nullptr && !Seh([&] { delete dsp; }, &c)) {
            NativeLog("exception 0x%08lx while destroying DfxDsp", c);
        }
        dsp = nullptr;
    };
    auto fail = [&](const char* what) {
        NativeLog("%s failed (exception 0x%08lx)", what, code);
        cleanup();
        started.set_value(TONE_ERR_INIT_FAILED);
        signalled = true;
        return TONE_ERR_INIT_FAILED;
    };

    if (!Seh([&] { dsp = new DfxDsp(); }, &code)) {
        return fail("DfxDsp construction");
    }
    NativeLog("DfxDsp constructed");
    if (!Seh([&] { passthru = new AudioPassthru(); }, &code)) {
        return fail("AudioPassthru construction");
    }
    NativeLog("AudioPassthru constructed");

    int init_result = -1;
    if (!Seh([&] { init_result = passthru->init(); }, &code)) {
        return fail("AudioPassthru::init");
    }
    NativeLog("AudioPassthru::init() returned %d", init_result);
    if (init_result != 0) {
        NativeLog("audio system could not be initialised (is the FxSound driver installed?)");
        cleanup();
        started.set_value(TONE_ERR_INIT_FAILED);
        signalled = true;
        return TONE_ERR_INIT_FAILED;
    }
    if (!Seh([&] { passthru->setDspProcessingModule(dsp); }, &code)) {
        return fail("setDspProcessingModule");
    }
    NativeLog("DSP ready");
    tone::CreateChain();
    DfxDsp::setPostProcess(tone::PostProcessFn(), nullptr);

    // DfxDsp only carries the audio: bypassed and with its equalizer off (which also drops its gain and balance)
    // it passes the samples through unchanged, and all processing is in
    // the chain behind it (see engine/tests/null_test.cpp). Power is therefore the engine's own flag, which
    // makes the worker pump processTimer (starting the processing thread and making the FxSound device the
    // Windows default).
    if (!Seh([&] { dsp->powerOn(false); dsp->eqOn(false); }, &code)) {
        return fail("DfxDsp bypass");
    }
    g_engine.power = true;
    tone::SetPostPower(true);

    std::unique_lock<std::mutex> lock(g_engine.mutex);
    g_engine.dsp = dsp;
    g_engine.running = true;
    started.set_value(TONE_OK);
    signalled = true;

    bool timer_fault_logged = false;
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
                result = item.first(*passthru, *dsp, g_engine.power);
            } catch (...) {
            }
            item.second.set_value(result);
        }
        if (g_engine.restore_pending) {
            g_engine.restore_pending = false;
            if (!Seh([&] { passthru->restoreDefaultPlaybackDevice(); }, &code) && !timer_fault_logged) {
                NativeLog("exception 0x%08lx in restoreDefaultPlaybackDevice", code);
            }
        }
        if (g_engine.power) {
            if (!Seh([&] { passthru->processTimer(); }, &code) && !timer_fault_logged) {
                timer_fault_logged = true;
                NativeLog("exception 0x%08lx in processTimer (further occurrences not logged)", code);
            }
        }
    }

    NativeLog("shutting down");
    DfxDsp::setPostProcess(nullptr, nullptr);
    dsp->powerOn(false);
    g_engine.power = false;
    g_engine.dsp = nullptr;
    g_engine.running = false;
    for (auto& item : g_engine.tasks) {
        item.second.set_value(TONE_ERR_NOT_INITIALIZED);
    }
    g_engine.tasks.clear();
    Seh([&] { passthru->restoreDefaultPlaybackDevice(); }, &code);
    lock.unlock();
    cleanup();
    NativeLog("shutdown complete");
    return TONE_OK;
}

void WorkerMain(std::promise<int32_t> started)
{
    NativeLog("worker started");
    HRESULT com = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    NativeLog("CoInitializeEx(MTA) hr=0x%08lx", static_cast<unsigned long>(com));

    bool signalled = false;
    try {
        RunWorker(started, signalled);
    } catch (...) {
        NativeLog("C++ exception escaped the worker");
        if (!signalled) {
            started.set_value(TONE_ERR_INIT_FAILED);
        }
    }

    if (SUCCEEDED(com)) {
        CoUninitialize();
    }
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
    return tone::WithDsp([&](DfxDsp&) -> int32_t {
        g_engine.power = (on != 0);
        tone::SetPostPower(on != 0);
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
    return tone::WithDsp([&](DfxDsp&) -> int32_t {
        *on = g_engine.power ? 1 : 0;
        return TONE_OK;
    });
}

}
