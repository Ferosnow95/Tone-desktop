// The audio path after DfxDsp: a fixed-block FIFO around preamp, filters, Tone's sound engine, the session effects
// (engine/androidfx, where Android's output session has them) and the fades
// (the audio-thread half of CaptureEngine.kt and FxStage.kt). Portable C++20.
//
// Process belongs to the audio thread and never allocates, locks or waits (the engine itself is entered with a
// bounded try-lock). Everything else belongs to one control thread. A second thread owned by the chain builds a
// new engine when the sample rate changes.
#pragma once

#include <atomic>
#include <cstdint>
#include <memory>
#include <mutex>
#include <thread>
#include <vector>

#include "biquad.h"
#include "jdsp_api.h"
#include "tone_afx.h"

namespace tone {

constexpr int kChainBlock = 256;
constexpr int kChainTapFrames = 8192;
constexpr int kChainMaxFilters = 128;
constexpr int kChainMaxChannels = 32;
constexpr int kChainHistory = 8192;  // frames kept for delaying the dry signal by the engine's own delay

enum class ChainEngineError { None = 0, Missing = 1, CreateFailed = 2 };

struct ChainStatus {
    uint32_t generation;  // goes up with every new engine: its settings have to be applied again
    int rate;
    int channels;
    bool engine_ready;  // an engine at the current rate exists
    ChainEngineError engine_error;
    bool invalid;  // something produced samples that were not finite or far too large
    uint32_t missed_blocks;
    float load_percent;
    int delay_frames;  // of the FIFO and the engine's limiter and resampler together
    int compander_frames;  // added by the compander while it is on, measured when the engine was built
};

class Chain {
public:
    // Applies settings to a new engine before the audio thread sees it. Called under the control lock.
    using RebuildHook = void (*)(const JdspApi& api, ToneJdsp* engine, void* user);

    // api may be null (the engine library is missing): audio then passes dry.
    explicit Chain(const JdspApi* api, RebuildHook hook = nullptr, void* user = nullptr);
    ~Chain();
    Chain(const Chain&) = delete;
    Chain& operator=(const Chain&) = delete;

    // Audio thread: interleaved float in place, any block size. The output is the processed input delayed by
    // kChainBlock frames.
    void Process(float* samples, int frames, int channels, int rate) noexcept;

    void SetPower(bool on) { power_.store(on); }
    bool Powered() const { return power_.load(); }
    void SetGain(float left_db, float right_db);
    bool SetFilters(const double* left, int left_count, const double* right, int right_count);
    // Fades to the signal without the engine so that a slow change can be made. Returns whether the audio
    // thread has let go of the engine (true as well when no audio is running).
    bool Gate(bool on, int timeout_ms);
    void Compare(bool on) { compare_.store(on); }
    // The limiter's true-peak mode, which decides whether the engine delays the signal (3 ms look-ahead). Kept
    // for later engines too.
    bool SetTruePeak(bool on);
    // The session effects of the current engine; false when there is none (no engine, or a rate above 192 kHz).
    bool SetSessionReverb(const tone_reverb* params, bool on);
    bool SetSessionVirtualizer(bool on, int strength);
    bool SetSessionLoudness(bool on, int gain_mb);
    bool SetSessionDynamics(const tone_dynamics* params, bool on);
    // Linear peaks since the last call: input L R, before the limiter L R, output L R.
    void TakePeaks(float* out6);
    float LimiterReductionDb() const { return reduction_db_.load(); }
    ChainStatus Status() const;
    // Whether audio went through in the last 200 ms.
    bool Active() const;
    // Copies the last frames of output (interleaved stereo) and returns how many.
    int ReadTap(float* out, int frames) const;

    // Runs fn(api, engine) serialised against rebuilds; returns unavailable when there is no engine.
    template <typename Fn>
    int WithEngine(int unavailable, Fn&& fn)
    {
        std::lock_guard<std::mutex> guard(control_);
        Engine* engine = current_.load();
        return engine ? fn(api_, engine->handle) : unavailable;
    }
    const JdspApi* Api() const { return has_api_ ? &api_ : nullptr; }

private:
    struct Engine {
        ToneJdsp* handle;
        int rate;
        int delay_true_peak;  // the engine's own delay in frames, measured when it was built
        int delay_plain;
        tone_afx* afx;  // null above 192 kHz
        bool dynamics = false;  // on: the only session effect that delays
        int compander = 0;      // the compander's own delay in frames
    };

    int EngineDelay(const Engine& engine) const;
    template <typename Fn>
    bool WithAfx(Fn&& fn);
    void RunBlock(int rate) noexcept;
    void Filter(float* buf, int fade) noexcept;
    bool Guard(float* buf) noexcept;
    void Finish(const float* mixed) noexcept;
    void Builder();
    void Build(int rate);
    int MeasureDelay(ToneJdsp* handle, int blocks = 16);
    int MeasureCompander(int rate, int without);
    void Delayed(const float* history, int delay, float* out) const noexcept;

    JdspApi api_;
    const bool has_api_;
    const RebuildHook hook_;
    void* const hook_user_;

    // shared
    std::atomic<bool> power_{true}, compare_{false}, gate_{false}, gate_ack_{false}, invalid_{false}, stop_{false};
    std::atomic<float> gain_l_{1}, gain_r_{1}, reduction_db_{0}, load_{0};
    std::atomic<float> peaks_[6] = {};
    std::atomic<int> wanted_rate_{48000}, rate_{48000}, channels_{2}, engine_error_{0};
    std::atomic<bool> true_peak_{true};  // the choice, applied to every engine
    std::atomic<int> delay_{0};
    std::atomic<uint32_t> generation_{0}, missed_{0}, wake_{0};
    std::atomic<int64_t> last_block_ms_{-1000000};
    std::atomic<Engine*> current_{nullptr};
    std::atomic<Engine*> engine_in_use_{nullptr};
    BiquadBank no_filters_;
    std::atomic<BiquadBank*> wanted_bank_{&no_filters_};
    std::atomic<BiquadBank*> bank_next_{nullptr}, bank_current_{nullptr}, bank_previous_{nullptr};
    std::unique_ptr<std::atomic<float>[]> tap_ = std::make_unique<std::atomic<float>[]>(kChainTapFrames * 2);
    std::atomic<uint64_t> tap_written_{0};

    // control side
    mutable std::mutex control_;
    std::vector<std::unique_ptr<BiquadBank>> banks_;
    std::thread builder_;

    // audio thread
    BiquadBank* bank_ = &no_filters_;
    BiquadBank* previous_ = &no_filters_;
    float old_bank_ = 0;
    int fill_ = 0;
    float in_[kChainBlock * 2] = {}, out_[kChainBlock * 2] = {};
    float pre_[kChainBlock * 2] = {}, wet_[kChainBlock * 2] = {}, mixed_[kChainBlock * 2] = {};
    float scratch_[kChainBlock * 2] = {};
    std::vector<float> extra_ = std::vector<float>((kChainMaxChannels - 2) * kChainHistory);
    int extra_at_ = 0;
    // too large for an object that may live on a stack; sized once, in the constructor
    std::vector<float> history_in_ = std::vector<float>(kChainHistory * 2);
    std::vector<float> history_pre_ = std::vector<float>(kChainHistory * 2);
    float dry_pre_[kChainBlock * 2] = {}, dry_in_[kChainBlock * 2] = {};
    int history_at_ = 0, dry_delay_ = 0, settle_ = 0;
    const Engine* last_engine_ = nullptr;
    float last_l_ = 1, last_r_ = 1, dry_ = 0, ab_ = 0, bypass_ = 0;
    float ms_out_ = 0, ms_in_ = 0, peak_hold_ = 0, ab_gain_ = 1;
};

}  // namespace tone
