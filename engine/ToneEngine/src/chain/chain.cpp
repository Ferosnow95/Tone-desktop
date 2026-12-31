#include "chain.h"

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstring>

#include "blockmath.h"

namespace tone {

namespace {

constexpr float kSilence = 1e-5f;
constexpr float kMaxSample = 1000.0f;

int64_t NowMs()
{
    return std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::steady_clock::now().time_since_epoch()).count();
}

void Raise(std::atomic<float>& a, float v)
{
    float old = a.load(std::memory_order_relaxed);
    while (v > old && !a.compare_exchange_weak(old, v, std::memory_order_relaxed)) {
    }
}

bool EngineRate(int rate) { return rate >= 8000 && rate <= 384000; }

}  // namespace

Chain::Chain(const JdspApi* api, RebuildHook hook, void* user)
    : api_(api ? *api : JdspApi{}), has_api_(api != nullptr), hook_(hook), hook_user_(user)
{
    if (!has_api_) {
        engine_error_ = int(ChainEngineError::Missing);
        return;
    }
    Build(48000);
    builder_ = std::thread([this] { Builder(); });
}

Chain::~Chain()
{
    stop_ = true;
    wake_++;
    wake_.notify_all();
    if (builder_.joinable()) builder_.join();
    if (Engine* e = current_.exchange(nullptr)) {
        api_.free(e->handle);
        tone_afx_destroy(e->afx);
        delete e;
    }
}

void Chain::Builder()
{
    int failed = 0;
    while (!stop_) {
        const uint32_t seen = wake_.load();
        const int rate = wanted_rate_.load();
        Engine* e = current_.load();
        if (EngineRate(rate) && rate != failed && (!e || e->rate != rate)) {
            Build(rate);
            Engine* built = current_.load();
            failed = built && built->rate == rate ? 0 : rate;
            continue;
        }
        if (!stop_) wake_.wait(seen);
    }
}

void Chain::Build(int rate)
{
    ToneJdsp* handle = api_.alloc();
    if (!handle) {
        engine_error_ = int(ChainEngineError::CreateFailed);
        return;
    }
    api_.set_sampling_rate(handle, float(rate), 0);
    // the first block sizes the engine's buffers, which must not happen on the audio thread
    const std::vector<float> silence(kChainBlock * 2);
    std::vector<float> scratch(kChainBlock * 2);
    api_.try_process(handle, silence.data(), scratch.data(), kChainBlock);
    // a new engine has the true-peak limiter on
    const int with_true_peak = MeasureDelay(handle);
    api_.set_limiter_true_peak(handle, 0);
    const int without = MeasureDelay(handle);

    Engine* fresh = new Engine{handle, rate, with_true_peak, without, tone_afx_create(rate)};
    fresh->compander = MeasureCompander(rate, without);
    Engine* old = nullptr;
    {
        std::lock_guard<std::mutex> guard(control_);
        api_.set_limiter_true_peak(handle, true_peak_);
        if (hook_) hook_(api_, handle, hook_user_);
        old = current_.exchange(fresh);
        delay_ = EngineDelay(*fresh);
        engine_error_ = int(ChainEngineError::None);
        invalid_ = false;
        generation_++;
    }
    if (!old) return;
    while (engine_in_use_.load() == old) std::this_thread::sleep_for(std::chrono::milliseconds(1));
    api_.free(old->handle);
    tone_afx_destroy(old->afx);
    delete old;
}

// The compander's analysis window delays by more than the dry path keeps, so it is only reported. Measured on an
// engine of its own, so that nothing of it is left in the one that plays.
int Chain::MeasureCompander(int rate, int without)
{
    ToneJdsp* handle = api_.alloc();
    if (!handle) return 0;
    api_.set_sampling_rate(handle, float(rate), 0);
    api_.set_limiter_true_peak(handle, 0);
    const double bands[14] = {95, 200, 400, 800, 1600, 3400, 7500};
    int delay = 0;
    if (api_.set_compander(handle, 1, 0.22f, 2, 0, bands, 14)) {
        const int blocks = rate / kChainBlock / 4;
        // silence first: it sizes the engine's buffers and lets the switch-on settle
        const std::vector<float> silence(kChainBlock * 2);
        std::vector<float> scratch(kChainBlock * 2);
        for (int block = 0; block < blocks; block++)
            api_.try_process(handle, silence.data(), scratch.data(), kChainBlock);
        delay = MeasureDelay(handle, blocks);
    }
    api_.free(handle);
    return std::max(0, delay - without);
}

// Where an impulse comes out of the engine; leaves it silent again.
int Chain::MeasureDelay(ToneJdsp* handle, int blocks)
{
    std::vector<float> in(kChainBlock * 2), out(kChainBlock * 2);
    int delay = 0;
    float peak = 0;
    for (int block = 0; block < blocks; block++) {
        in[0] = in[1] = block == 0 ? 0.5f : 0.0f;
        if (!api_.try_process(handle, in.data(), out.data(), kChainBlock)) break;
        for (int f = 0; f < kChainBlock; f++) {
            if (std::fabs(out[2 * f]) > peak) {
                peak = std::fabs(out[2 * f]);
                delay = block * kChainBlock + f;
            }
        }
    }
    return blocks > 16 ? delay : std::min(delay, kChainHistory - kChainBlock - 1);
}

bool Chain::SetTruePeak(bool on)
{
    std::lock_guard<std::mutex> guard(control_);
    true_peak_ = on;
    Engine* engine = current_.load();
    if (!engine || !api_.set_limiter_true_peak(engine->handle, on)) return false;
    delay_ = EngineDelay(*engine);
    return true;
}

// Caller holds the control lock.
int Chain::EngineDelay(const Engine& engine) const
{
    const int own = true_peak_ ? engine.delay_true_peak : engine.delay_plain;
    const int session = engine.dynamics && engine.afx ? tone_afx_latency_frames(engine.afx) : 0;
    return std::min(own + session, kChainHistory - kChainBlock - 1);
}

template <typename Fn>
bool Chain::WithAfx(Fn&& fn)
{
    std::lock_guard<std::mutex> guard(control_);
    Engine* engine = current_.load();
    if (!engine || !engine->afx) return false;
    fn(*engine);
    delay_ = EngineDelay(*engine);
    return true;
}

bool Chain::SetSessionReverb(const tone_reverb* params, bool on)
{
    return WithAfx([&](Engine& e) { tone_afx_set_reverb(e.afx, params, on); });
}

bool Chain::SetSessionVirtualizer(bool on, int strength)
{
    return WithAfx([&](Engine& e) { tone_afx_set_virtualizer(e.afx, on, strength); });
}

bool Chain::SetSessionLoudness(bool on, int gain_mb)
{
    return WithAfx([&](Engine& e) { tone_afx_set_loudness(e.afx, on, gain_mb); });
}

bool Chain::SetSessionDynamics(const tone_dynamics* params, bool on)
{
    return WithAfx([&](Engine& e) {
        e.dynamics = on;
        tone_afx_set_dynamics(e.afx, params, on);
    });
}

void Chain::SetGain(float left_db, float right_db)
{
    gain_l_ = blockmath::Linear(left_db);
    gain_r_ = blockmath::Linear(right_db);
}

bool Chain::SetFilters(const double* left, int left_count, const double* right, int right_count)
{
    if (left_count < 0 || right_count < 0 || left_count > kChainMaxFilters || right_count > kChainMaxFilters ||
        (left_count && !left) || (right_count && !right))
        return false;
    for (int i = 0; i < left_count * 5; i++)
        if (!std::isfinite(left[i])) return false;
    for (int i = 0; i < right_count * 5; i++)
        if (!std::isfinite(right[i])) return false;

    BiquadBank* next = &no_filters_;
    if (left_count || right_count) {
        banks_.push_back(std::make_unique<BiquadBank>(left, left_count, right, right_count));
        next = banks_.back().get();
    }
    wanted_bank_.store(next);
    // Free the banks the audio thread has let go of. It moves a bank from next to current to previous, so they
    // are read in that order.
    std::erase_if(banks_, [&](const std::unique_ptr<BiquadBank>& b) {
        BiquadBank* p = b.get();
        return p != next && p != bank_next_.load() && p != bank_current_.load() && p != bank_previous_.load();
    });
    return true;
}

bool Chain::Gate(bool on, int timeout_ms)
{
    if (!on) {
        gate_ = false;
        return true;
    }
    gate_ack_ = false;
    gate_ = true;
    const int64_t until = NowMs() + timeout_ms;
    while (!gate_ack_) {
        if (NowMs() - last_block_ms_.load() > 200) return true;
        if (NowMs() >= until) return false;
        std::this_thread::sleep_for(std::chrono::milliseconds(2));
    }
    return true;
}

void Chain::TakePeaks(float* out6)
{
    for (int i = 0; i < 6; i++) out6[i] = peaks_[i].exchange(0);
}

ChainStatus Chain::Status() const
{
    std::lock_guard<std::mutex> guard(control_);
    const Engine* e = current_.load();
    return {generation_.load(), wanted_rate_.load(), channels_.load(), e && e->rate == wanted_rate_.load(),
            ChainEngineError(engine_error_.load()), invalid_.load(), missed_.load(), load_.load(), kChainBlock + delay_.load(),
            e ? e->compander : 0};
}

bool Chain::Active() const { return NowMs() - last_block_ms_.load() <= 200; }

int Chain::ReadTap(float* out, int frames) const
{
    const uint64_t written = tap_written_.load(std::memory_order_acquire);
    const int n = int(std::min<uint64_t>(std::max(0, std::min(frames, kChainTapFrames)), written));
    for (int i = 0; i < n; i++) {
        const size_t at = size_t((written - n + i) % kChainTapFrames) * 2;
        out[2 * i] = tap_[at].load(std::memory_order_relaxed);
        out[2 * i + 1] = tap_[at + 1].load(std::memory_order_relaxed);
    }
    return n;
}

void Chain::Process(float* samples, int frames, int channels, int rate) noexcept
{
    if (!samples || frames <= 0 || channels <= 0 || rate <= 0) return;
    const auto start = std::chrono::steady_clock::now();
    if (rate != wanted_rate_.load(std::memory_order_relaxed)) {
        wanted_rate_.store(rate);
        wake_++;
        wake_.notify_all();
    }
    if (channels != channels_.load(std::memory_order_relaxed)) {
        channels_.store(channels);
        std::fill(extra_.begin(), extra_.end(), 0.0f);
    }
    const int extra = std::min(channels, kChainMaxChannels) - 2;
    int extra_delay = kChainBlock + (power_.load(std::memory_order_relaxed) ? dry_delay_ : 0);
    for (int f = 0; f < frames; f++) {
        float* x = samples + size_t(f) * channels;
        const float l = x[0];
        const float r = channels >= 2 ? x[1] : l;
        x[0] = out_[2 * fill_];
        if (channels >= 2) x[1] = out_[2 * fill_ + 1];
        in_[2 * fill_] = l;
        in_[2 * fill_ + 1] = r;
        // further channels are only delayed, by as much as the first two
        for (int c = 0; c < extra; c++) {
            float* ring = extra_.data() + c * kChainHistory;
            ring[extra_at_] = x[2 + c];
            x[2 + c] = ring[(extra_at_ - extra_delay + kChainHistory) % kChainHistory];
        }
        extra_at_ = (extra_at_ + 1) % kChainHistory;
        if (++fill_ == kChainBlock) {
            RunBlock(rate);
            fill_ = 0;
            extra_delay = kChainBlock + (power_.load(std::memory_order_relaxed) ? dry_delay_ : 0);
        }
    }
    const std::chrono::duration<float> took = std::chrono::steady_clock::now() - start;
    const float percent = took.count() * 100.0f * rate / frames;
    const float load = load_.load(std::memory_order_relaxed);
    load_.store(load + (percent - load) * 0.05f, std::memory_order_relaxed);
}

void Chain::Filter(float* buf, int fade) noexcept
{
    BiquadBank* wanted = wanted_bank_.load();
    if (old_bank_ <= 0 && wanted != bank_) {
        bank_next_.store(wanted);
        // unchanged after announcing it, so the control side will not free it
        if (wanted_bank_.load() == wanted) {
            previous_ = bank_;
            bank_previous_.store(previous_);
            bank_ = wanted;
            bank_current_.store(bank_);
            if (bank_ != &no_filters_) bank_->Carry(*previous_);
            old_bank_ = 1;
        }
    }
    if (old_bank_ > 0) {
        std::memcpy(scratch_, buf, sizeof(scratch_));
        previous_->Process(scratch_, kChainBlock);
        bank_->Process(buf, kChainBlock);
        old_bank_ = blockmath::Crossfade(buf, scratch_, kChainBlock, old_bank_, 0, fade);
    } else {
        bank_->Process(buf, kChainBlock);
    }
}

// Silences a block that holds anything not finite or absurdly large; returns false when it did.
bool Chain::Guard(float* buf) noexcept
{
    for (int i = 0; i < kChainBlock * 2; i++) {
        if (!(std::fabs(buf[i]) <= kMaxSample)) {
            std::memset(buf, 0, sizeof(float) * kChainBlock * 2);
            return false;
        }
    }
    return true;
}

// The block that was written to the history delay frames before the newest one.
void Chain::Delayed(const float* history, int delay, float* out) const noexcept
{
    for (int i = 0; i < kChainBlock; i++) {
        const int at = (history_at_ + i - delay + kChainHistory) % kChainHistory;
        out[2 * i] = history[2 * at];
        out[2 * i + 1] = history[2 * at + 1];
    }
}

void Chain::Finish(const float* mixed) noexcept
{
    std::memcpy(out_, mixed, sizeof(out_));
    const uint64_t written = tap_written_.load(std::memory_order_relaxed);
    for (int i = 0; i < kChainBlock; i++) {
        const size_t at = size_t((written + i) % kChainTapFrames) * 2;
        tap_[at].store(mixed[2 * i], std::memory_order_relaxed);
        tap_[at + 1].store(mixed[2 * i + 1], std::memory_order_relaxed);
    }
    tap_written_.store(written + kChainBlock, std::memory_order_release);
    float peak[2];
    blockmath::Peaks(mixed, kChainBlock, peak);
    Raise(peaks_[4], peak[0]);
    Raise(peaks_[5], peak[1]);
}

void Chain::RunBlock(int rate) noexcept
{
    using namespace blockmath;
    constexpr int n = kChainBlock;
    const int fade = std::max(1, rate * 12 / 1000);
    last_block_ms_.store(NowMs(), std::memory_order_relaxed);

    float in_peak[2];
    Peaks(in_, n, in_peak);
    Raise(peaks_[0], in_peak[0]);
    Raise(peaks_[1], in_peak[1]);

    const bool power = power_.load();
    const bool gating = gate_.load();
    const float l = gain_l_.load(), r = gain_r_.load();
    Gain(in_, pre_, n, last_l_, last_r_, l, r);
    last_l_ = l;
    last_r_ = r;
    Filter(pre_, fade);

    // The engine delays what it processes, so the signals it is faded against are delayed as much. A change of
    // that delay is only taken over while they are not heard.
    if (dry_ <= 0) dry_delay_ = delay_.load();
    std::memcpy(history_in_.data() + history_at_ * 2, in_, sizeof(in_));
    std::memcpy(history_pre_.data() + history_at_ * 2, pre_, sizeof(pre_));
    Delayed(history_in_.data(), dry_delay_, dry_in_);
    Delayed(history_pre_.data(), dry_delay_, dry_pre_);
    history_at_ = (history_at_ + n) % kChainHistory;

    Engine* engine = current_.load();
    engine_in_use_.store(engine);
    // replaced in between: leave it alone for this block
    if (current_.load() != engine) engine = nullptr;
    const bool usable = engine && engine->rate == rate;
    bool processed = false;
    if (usable && !(gating && dry_ >= 1)) {
        processed = api_.try_process(engine->handle, pre_, wet_, n) != 0;
        if (!processed) missed_.fetch_add(1, std::memory_order_relaxed);
        // where Android's output session has them: after the capture engine, ahead of the clamp
        if (processed && engine->afx) tone_afx_process(engine->afx, wet_, n);
    }
    // An engine that is new, or was left out while gated, first gives out what it still holds (limiter look-ahead,
    // reverb tail). It runs unheard until that is gone. A block missed because it was busy does not count.
    if (processed && engine != last_engine_) settle_ = std::max(2, rate * 3 / 20 / n);
    if (processed)
        last_engine_ = engine;
    else if (!usable || (gating && dry_ >= 1))
        last_engine_ = nullptr;
    float pre_peak[2];
    if (processed && settle_ > 0) {
        settle_--;
        std::memcpy(mixed_, dry_pre_, sizeof(mixed_));
        api_.get_pre_limiter_peaks(engine->handle, pre_peak);
        Peaks(dry_pre_, n, pre_peak);
        reduction_db_ = 0;
        dry_ = 1;
    } else if (processed) {
        std::memcpy(mixed_, wet_, sizeof(mixed_));
        if (!Guard(mixed_)) invalid_ = true;
        api_.get_pre_limiter_peaks(engine->handle, pre_peak);
        reduction_db_ = api_.get_limiter_gain_reduction_db(engine->handle);
        dry_ = Crossfade(mixed_, dry_pre_, n, dry_, gating ? 1.0f : 0.0f, fade);
    } else {
        std::memcpy(mixed_, dry_pre_, sizeof(mixed_));
        Peaks(dry_pre_, n, pre_peak);
        reduction_db_ = 0;
        dry_ = 1;
    }
    engine_in_use_.store(nullptr);
    if (gating && dry_ >= 1) gate_ack_ = true;
    Raise(peaks_[2], pre_peak[0]);
    Raise(peaks_[3], pre_peak[1]);

    const float peak = std::max(in_peak[0], in_peak[1]);
    if (peak >= kSilence) {
        // short-term RMS with a time constant of about 0.4 s
        const float step = n / (rate * 0.4f);
        ms_out_ += (MeanSquare(mixed_, n) - ms_out_) * step;
        ms_in_ += (MeanSquare(in_, n) - ms_in_) * step;
    }
    // Android's 0.98 is per 1024 frames at 48 kHz
    peak_hold_ = std::max(peak, peak_hold_ * std::pow(0.98f, n * 48000.0f / (1024.0f * rate)));
    const float want_ab = compare_.load() ? 1.0f : 0.0f;
    if (ab_ > 0 || want_ab > 0) {
        const float next = CompareGain(ms_out_, ms_in_, peak_hold_);
        Gain(dry_in_, scratch_, n, ab_gain_, ab_gain_, next, next);
        ab_gain_ = next;
        // the ramp starts at the previous block's gain, which may be too high for this block's peak
        for (float& v : scratch_) v = std::clamp(v, -1.0f, 1.0f);
        ab_ = Crossfade(mixed_, scratch_, n, ab_, want_ab, fade);
    }
    if (!Guard(mixed_)) invalid_ = true;
    for (float& v : mixed_) v = std::clamp(v, -1.0f, 1.0f);
    // Switched off, the output is the input itself, delayed by the FIFO alone. Everything keeps running so that
    // nothing old comes out of the engine when it is switched on again.
    if (!power && bypass_ >= 1) {
        Finish(in_);
        return;
    }
    if (!power || bypass_ > 0) bypass_ = Crossfade(mixed_, in_, n, bypass_, power ? 0.0f : 1.0f, fade);
    Finish(mixed_);
}

}  // namespace tone
