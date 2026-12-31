/* Impulse response reader: ReadImpulseResponseToFloat of JdspImpResToolbox.c without JNI, with UTF-8 paths.
 * The toolbox is included whole for its helpers and for the resampler tables it sets up on load. */
#define TONE_NO_JNI
typedef int jint;
typedef int jsize;
/* libjamesdsp has its own copies of these (two libraries on Android, one here) */
#define LLbitReversalTbl tone_ir_bit_reversal_table
#define LLIntegerLog2 tone_ir_integer_log2
#define LLRevBits tone_ir_rev_bits
#define channel_splitFloat tone_ir_split
#define reverse tone_ir_reverse
#define shift tone_ir_shift
#define JamesDSPOfflineResampling tone_ir_resample
#include "libjdspimptoolbox/main/JdspImpResToolbox.c"
#include "tone_jdsp.h"

/* The whole file in memory, so that one reader serves every format and any path. */
static void* read_file(const char* path, size_t* size)
{
#ifdef _WIN32
    wchar_t wide[4096];
    if (!MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, path, -1, wide, 4096))
        return 0;
    FILE* f = _wfopen(wide, L"rb");
#else
    FILE* f = fopen(path, "rb");
#endif
    if (!f)
        return 0;
    void* data = 0;
    if (!fseek(f, 0, SEEK_END)) {
        const long length = ftell(f);
        rewind(f);
        if (length > 0 && (data = malloc((size_t)length)) && fread(data, 1, (size_t)length, f) == (size_t)length) {
            *size = (size_t)length;
        } else {
            free(data);
            data = 0;
        }
    }
    fclose(f);
    return data;
}

static float* load_file(const char* path, double target_rate, unsigned int* channels, drwav_uint64* frames)
{
    unsigned int rate = 1;
    const char* ext = get_filename_ext(path);
    float* data = 0;
    size_t size = 0;
    void* file = read_file(path, &size);
    if (!file)
        return 0;
    if (!strncmp(ext, "wav", 5) || !strncmp(ext, "irs", 5))
        data = drwav_open_memory_and_read_pcm_frames_f32(file, size, channels, &rate, frames, 0);
    if (!strncmp(ext, "flac", 5))
        data = drflac_open_memory_and_read_pcm_frames_f32(file, size, channels, &rate, frames, 0);
    if (!strncmp(ext, "mp3", 5)) {
        drmp3_config config;
        data = drmp3_open_memory_and_read_pcm_frames_f32(file, size, &config, frames, 0);
        if (data) {
            *channels = config.channels;
            rate = config.sampleRate;
        }
    }
    free(file);
    if (!data)
        return 0;
    if (*channels < 1 || *frames <= 0) {
        free(data);
        return 0;
    }
    const double ratio = target_rate / (double)rate;
    if (ratio != 1.0) {
        const int length = (int)ceil(*frames * ratio);
        float* resampled = (float*)calloc((size_t)length * *channels, sizeof(float));
        if (resampled)
            JamesDSPOfflineResampling(data, resampled, *frames, length, *channels, ratio, 1);
        *frames = length;
        free(data);
        return resampled;
    }
    return data;
}

float* tone_jdsp_read_impulse_response(const char* path, int32_t target_rate, int32_t* info4,
                                       int32_t conv_mode, const int32_t* advanced6)
{
    if (!path || !*path || !info4 || !advanced6 || target_rate <= 0)
        return 0;
    unsigned int channels = 0;
    drwav_uint64 frames = 0;
    float* data = load_file(path, target_rate, &channels, &frames);
    if (!data || channels == 0 || channels == 3 || channels > 4) {
        free(data);
        return 0;
    }

    int adv[6];
    for (int i = 0; i < 6; i++)
        adv[i] = advanced6[i];
    const int valid = validateAdvImpParameter((int)frames, conv_mode, adv, 6);
    if (!valid) {
        const int fallback[6] = { -80, -100, 0, 0, 0, 0 };
        for (int i = 0; i < 6; i++)
            adv[i] = fallback[i];
    }

    float* split[4];
    const int alloc = frames < 8 ? 8 : (int)frames;
    for (unsigned int i = 0; i < channels; i++)
        split[i] = (float*)calloc(conv_mode == 2 ? (size_t)alloc * 2 : (size_t)frames, sizeof(float));
    channel_splitFloat(data, (unsigned int)frames, split, channels);
    int32_t crc;
    if (conv_mode > 0) {
        free(data);
        int range[2];
        const float start_cut = adv[0];
        const float end_cut = adv[1];
        if (conv_mode == 1) {
            checkStartEnd(split, channels, (int)frames, start_cut, end_cut, range);
        } else {
            range[0] = 0;
            range[1] = alloc * 2;
        }
        float* out[4];
        int length = range[1] - range[0];
        if (conv_mode == 1) {
            for (unsigned int i = 0; i < channels; i++) {
                out[i] = &split[i][range[0]];
                circshift(out[i], length, adv[i + 2]);
                for (int j = 0; j < adv[i + 2] - 1; j++)
                    out[i][j] = 0.0f;
            }
        } else {
            fftData fd;
            initMpsFFTData(&fd, length, -80.0f);
            for (unsigned int i = 0; i < channels; i++)
                mps(&fd, &split[i][range[0]], split[i]);
            freeMpsFFTData(&fd);
            checkStartEnd(split, channels, alloc, start_cut, end_cut, range);
            length = range[1];
            for (unsigned int i = 0; i < channels; i++) {
                out[i] = &split[i][0];
                circshift(out[i], length, adv[i + 2]);
                for (int j = 0; j < adv[i + 2] - 1; j++)
                    out[i][j] = 0.0f;
            }
        }
        frames = length;
        data = (float*)malloc((size_t)length * channels * sizeof(float));
        crc = channel_joinFloat_crc(out, channels, data, length);
    } else {
        for (unsigned int i = 0; i < channels; i++) {
            circshift(split[i], (int)frames, adv[i + 2]);
            for (int j = 0; j < adv[i + 2] - 1; j++)
                split[i][j] = 0.0f;
        }
        crc = channel_joinFloat_crc(split, channels, data, (unsigned int)frames);
    }
    for (unsigned int i = 0; i < channels; i++)
        free(split[i]);
    info4[0] = (int)channels;
    info4[1] = (int)frames;
    info4[2] = crc;
    info4[3] = valid;
    return data;
}

void tone_jdsp_free_buffer(float* buffer) { free(buffer); }
