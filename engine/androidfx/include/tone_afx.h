/*
 * The effects that Tone for Android gets from the platform, as a portable library: environmental
 * reverb, loudness enhancer, virtualizer and dynamics processing, run in the order in which Android
 * runs them on an audio session.
 *
 * Audio is interleaved stereo float, TONE_AFX_FRAMES frames per call. tone_afx_process belongs to
 * the audio thread; it takes no lock and allocates nothing. The other functions, except create and
 * destroy, may be called from any other thread while it runs.
 */
#ifndef TONE_AFX_H
#define TONE_AFX_H

#ifdef __cplusplus
extern "C" {
#endif

#define TONE_AFX_FRAMES 256
#define TONE_AFX_EQ_BANDS 30
#define TONE_AFX_MBC_BANDS 4

typedef struct tone_afx tone_afx;

/* android.media.audiofx.EnvironmentalReverb settings, in its units. */
typedef struct {
    int room_mb;              /* -9000..0 */
    int room_hf_mb;           /* -9000..0 */
    int decay_ms;             /* up to 7000 */
    int decay_hf_ratio;       /* 100..2000 permille */
    int reflections_mb;       /* accepted, not used: the reverb has no early reflections */
    int reflections_delay_ms; /* accepted, not used */
    int reverb_mb;            /* -9000..2000 */
    int reverb_delay_ms;      /* 0..100, delay before the reverb */
    int diffusion;            /* 0..1000 permille */
    int density;              /* 0..1000 permille */
} tone_reverb;

typedef struct {
    int enabled;
    float cutoff_hz; /* upper edge of the band */
    float attack_ms, release_ms, ratio, threshold_db, knee_db;
    float noise_gate_db, expander_ratio, pre_gain_db, post_gain_db;
} tone_mbc_band;

/* Everything Tone writes to DynamicsProcessing. EQ cutoffs are the upper band edges, ascending. */
typedef struct {
    float input_gain_db[2];
    int pre_eq_on;
    float pre_cutoff_hz[TONE_AFX_EQ_BANDS];
    float pre_gain_db[TONE_AFX_EQ_BANDS];
    int mbc_on;
    tone_mbc_band mbc[TONE_AFX_MBC_BANDS];
    int post_eq_on;
    float post_cutoff_hz[TONE_AFX_EQ_BANDS];
    float post_gain_db[TONE_AFX_EQ_BANDS];
    int limiter_on;
    float limiter_attack_ms, limiter_release_ms, limiter_ratio;
    float limiter_threshold_db, limiter_post_gain_db;
} tone_dynamics;

/* Sample rate in Hz. Returns NULL if out of memory or the rate is outside 8000..192000. */
tone_afx *tone_afx_create(int sample_rate);
void tone_afx_destroy(tone_afx *fx);

/* Processes in place. frames must be TONE_AFX_FRAMES; other sizes are left untouched. */
void tone_afx_process(tone_afx *fx, float *interleaved, int frames);

/* Each setter switches its stage on or off with a 12 ms fade. params may be NULL to keep the
 * previous ones. */
void tone_afx_set_reverb(tone_afx *fx, const tone_reverb *params, int on);
void tone_afx_set_loudness(tone_afx *fx, int on, int gain_mb);
void tone_afx_set_virtualizer(tone_afx *fx, int on, int strength /* 0..1000 */);
void tone_afx_set_dynamics(tone_afx *fx, const tone_dynamics *params, int on);

/* Clears all audio state (tails, envelopes) before the next block. Settings stay. */
void tone_afx_reset(tone_afx *fx);

/* Delay in frames that dynamics processing adds while it is on. The other stages add none. */
int tone_afx_latency_frames(const tone_afx *fx);

/* Flat EQ on the given band edges (Tone's grid if NULL), everything else neutral and off. */
void tone_afx_dynamics_neutral(tone_dynamics *params, const float *eq_cutoffs_hz);

#ifdef __cplusplus
}
#endif
#endif
