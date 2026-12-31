/* Host check of the extra effects: each one is run on real signals through the engine as the app builds it. */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "jdsp_header.h"

#define FS 48000
#define N 1024
#define LEN (N * 144)
#define TAIL (N * 96) /* measurements use what follows the settling time */
#define PI 3.141592653589793

static float in[LEN * 2], out[LEN * 2];
static int failures;

#define CHECK(c, ...) do { const int ok_ = (c); printf("%s ", ok_ ? "  ok  " : "  FAIL"); printf(__VA_ARGS__); printf("\n"); if (!ok_) failures++; } while (0)

static JamesDSPLib *make(void)
{
	JamesDSPLib *d = (JamesDSPLib *)calloc(1, sizeof(JamesDSPLib));
	JamesDSPInit(d, 128, FS);
	JLimiterSetCoefficients(d, -0.1, 60.0);
	return d;
}
static void drop(JamesDSPLib *d) { JamesDSPFree(d); free(d); }
static void process(JamesDSPLib *d) { for (int i = 0; i < LEN; i += N) d->processFloatMultiplexd(d, in + 2 * i, out + 2 * i, N); }

static void sine(double fl, double al, double fr, double ar)
{
	for (int i = 0; i < LEN; i++)
	{
		in[2 * i] = (float)(al * sin(2 * PI * fl * i / FS));
		in[2 * i + 1] = (float)(ar * sin(2 * PI * fr * i / FS));
	}
}
/* different tones plus noise per channel: has a centre, sides and a wide spectrum */
static void music(void)
{
	unsigned s = 1;
	for (int i = 0; i < LEN; i++)
	{
		double n[2];
		for (int c = 0; c < 2; c++) { s = s * 1103515245u + 12345u; n[c] = ((s >> 16) & 0x7fff) / 16384.0 - 1.0; }
		const double mid = 0.15 * sin(2 * PI * 440.0 * i / FS) + 0.12 * sin(2 * PI * 70.0 * i / FS);
		in[2 * i] = (float)(mid + 0.08 * sin(2 * PI * 1250.0 * i / FS) + 0.05 * n[0]);
		in[2 * i + 1] = (float)(mid + 0.08 * sin(2 * PI * 3100.0 * i / FS) + 0.05 * n[1]);
	}
}
/* amplitude of one frequency in one channel over the settled part */
static double amp(const float *b, int ch, double f)
{
	double re = 0, im = 0;
	const int n = LEN - TAIL;
	for (int i = 0; i < n; i++)
	{
		const double w = 0.5 - 0.5 * cos(2 * PI * i / n);
		re += w * b[2 * (i + TAIL) + ch] * cos(2 * PI * f * i / FS);
		im -= w * b[2 * (i + TAIL) + ch] * sin(2 * PI * f * i / FS);
	}
	return 4.0 * sqrt(re * re + im * im) / n;
}
static double gainDb(int ch, double f) { return 20 * log10((amp(out, ch, f) + 1e-12) / (amp(in, ch, f) + 1e-12)); }
static double rms(const float *b)
{
	double s = 0;
	for (int i = TAIL * 2; i < LEN * 2; i++) s += (double)b[i] * b[i];
	return sqrt(s / (2 * (LEN - TAIL)));
}
static int allFinite(void) { for (int i = 0; i < LEN * 2; i++) if (!isfinite(out[i])) return 0; return 1; }
/* largest sample difference from the input at the best delay */
static double difference(void)
{
	double best = 1e9;
	for (int delay = 0; delay < 600; delay++)
	{
		double m = 0;
		for (int i = TAIL * 2; i < (LEN - 600) * 2 && m < best; i++)
		{
			const double e = fabs(out[i + 2 * delay] - in[i]);
			if (e > m) m = e;
		}
		if (m < best) best = m;
	}
	return best;
}

static char *slurp(const char *path)
{
	FILE *f = fopen(path, "rb");
	if (!f) return 0;
	fseek(f, 0, SEEK_END);
	const long n = ftell(f);
	rewind(f);
	char *s = (char *)calloc((size_t)n + 1, 1);
	if (fread(s, 1, (size_t)n, f) != (size_t)n) { free(s); s = 0; }
	fclose(f);
	return s;
}

static int liveprog(JamesDSPLib *d, char *code)
{
	LiveProgDisable(d, 1);
	const int r = LiveProgStringParser(d, 1, code);
	if (r > 0) LiveProgEnable(d, 1);
	return r;
}

static void tube(void)
{
	puts("vacuum tube (scalar path; the arm64 build uses the NEON one)");
	sine(1000, 0.4, 1000, 0.4);
	JamesDSPLib *d = make();
	VacuumTubeEnable(d);
	VacuumTubeSetGain(d, 12.0);
	process(d);
	const double h1 = amp(out, 0, 1000), h2 = amp(out, 0, 2000);
	CHECK(allFinite() && h2 / h1 > 0.005, "12 dB drive: second harmonic %.1f dB below the tone", -20 * log10(h2 / h1 + 1e-12));
	for (double db = -3; db <= 12; db += 3)
	{
		JamesDSPLib *t = make();
		VacuumTubeEnable(t);
		VacuumTubeSetGain(t, db);
		process(t);
		printf("         drive %+.0f dB: fundamental %.3f, 2nd harmonic %.5f, peak rms %.3f\n", db, amp(out, 0, 1000), amp(out, 0, 2000), rms(out));
		drop(t);
	}
	VacuumTubeSetGain(d, 2.0);
	process(d);
	const double low = amp(out, 0, 2000) / amp(out, 0, 1000);
	CHECK(low < h2 / h1 && low > 0.0005, "2 dB drive: %.1f dB below", -20 * log10(low + 1e-12));
	drop(d);
}

static void virtualBass(void)
{
	puts("virtual bass");
	sine(45, 0.3, 45, 0.3);
	JamesDSPLib *d = make();
	VirtualBassSetParams(d, 1.0f, 85.0f);
	VirtualBassEnable(d);
	process(d);
	const double f = amp(out, 0, 45), h2 = amp(out, 0, 90), h3 = amp(out, 0, 135);
	CHECK(allFinite() && h2 > 0.03 && h3 > 0.01, "45 Hz tone %.3f gains harmonics at 90 Hz %.3f and 135 Hz %.3f", f, h2, h3);
	sine(1000, 0.3, 1000, 0.3);
	process(d);
	CHECK(fabs(gainDb(0, 1000)) < 0.2 && amp(out, 0, 2000) < 0.002, "1 kHz passes (%.2f dB), nothing added above the cutoff", gainDb(0, 1000));
	drop(d);
}

/* ratio of the loud to the quiet bursts of a tone that alternates every 50 ms */
static double burstRatio(const float *b)
{
	/* the delay is where the output envelope lines up best with the input */
	int delay = 0;
	double best = -1;
	for (int k = 0; k < 4800; k += 24)
	{
		double s = 0;
		double sharp = 0, soft = 0;
		for (int i = TAIL; i < LEN - 4800; i++) if ((i % 4800) < 2400) sharp += fabs(b[2 * (i + k)]); else soft += fabs(b[2 * (i + k)]);
		if (sharp / (soft + 1e-9) > best) { best = sharp / (soft + 1e-9); delay = k; }
	}
	double loud = 0, quiet = 0;
	for (int i = TAIL; i < LEN - 4800; i++)
	{
		const int phase = i % 4800;
		if (phase > 100 && phase < 2300) loud += (double)b[2 * (i + delay)] * b[2 * (i + delay)];
		if (phase > 2500 && phase < 4700) quiet += (double)b[2 * (i + delay)] * b[2 * (i + delay)];
	}
	return 10 * log10(loud / quiet);
}
static void compander(void)
{
	puts("compander (works on how far a moment is above its own recent average)");
	double freq[7] = { 95, 200, 400, 800, 1600, 3400, 7500 };
	for (int res = 0; res < 4; res++)
	{
		double r[3];
		for (int k = 0; k < 3; k++)
		{
			double gains[7];
			for (int i = 0; i < 7; i++) gains[i] = (k - 1) * 0.8;
			for (int i = 0; i < LEN; i++)
				in[2 * i] = in[2 * i + 1] = (float)(((i % 4800) < 2400 ? 0.3 : 0.03) * sin(2 * PI * 1000.0 * i / FS));
			JamesDSPLib *d = make();
			CompressorSetParam(d, 0.22f, 2, res, 0);
			CompressorSetGain(d, freq, gains, 1);
			CompressorEnable(d, 1);
			process(d);
			r[k] = burstRatio(out);
			if (!allFinite()) failures++;
			drop(d);
		}
		CHECK(r[0] < r[1] - 0.5 && r[2] > r[1] + 0.5, "resolution %d: loud over quiet %.1f dB at -0.8, %.1f dB at 0, %.1f dB at +0.8", res, r[0], r[1], r[2]);
	}
}

static void ddc(const char *dir)
{
	puts("DDC");
	const char *names[3] = { "Butterworth", "FrontRearContrast", "mh750" };
	for (int i = 0; i < 3; i++)
	{
		char path[1024];
		snprintf(path, sizeof(path), "%s/%s.vdc", dir, names[i]);
		char *text = slurp(path);
		JamesDSPLib *d = make();
		if (text) DDCStringParser(d, text);
		const int ok = text && DDCEnable(d, 1) > 0;
		music();
		process(d);
		CHECK(ok && allFinite() && rms(out) > 0.01 && difference() > 0.001, "%s loads and changes the sound (rms %.3f)", names[i], rms(out));
		drop(d);
		free(text);
	}
}

static void loudness(void)
{
	puts("dynamic loudness");
	JamesDSPLib *d = make();
	DynamicLoudnessSetParams(d, 80, 1.0);
	DynamicLoudnessEnable(d);
	sine(50, 0.05, 1000, 0.05);
	DynamicLoudnessSetVolumeAttenuation(d, 0);
	process(d);
	CHECK(fabs(gainDb(0, 50)) < 0.1, "full volume is flat");
	DynamicLoudnessSetVolumeAttenuation(d, 30);
	process(d);
	CHECK(gainDb(0, 50) > 6 && fabs(gainDb(1, 1000)) < 0.5, "30 dB down: 50 Hz %+.1f dB, 1 kHz %+.1f dB", gainDb(0, 50), gainDb(1, 1000));
	drop(d);
}

static void earSafety(void)
{
	puts("ear safety");
	JamesDSPLib *d = make();
	EarSafetySetParams(d, 0, 0, 100, 82);
	EarSafetyEnable(d);
	sine(1000, 0.5, 1000, 0.5);
	process(d);
	CHECK(difference() < 1e-4 && fabs(d->earSafety.currentEstimatedDba - 94) < 1.0, "monitor only: untouched, estimate %.1f dBA", d->earSafety.currentEstimatedDba);
	EarSafetySetParams(d, 0, 1, 100, 82);
	process(d);
	CHECK(d->earSafety.currentReductionDb < -6 && fabs(gainDb(0, 1000) - d->earSafety.currentReductionDb) < 1, "spike guard: %.1f dB, estimate %.1f dBA", d->earSafety.currentReductionDb, d->earSafety.currentEstimatedDba);
	EarSafetySetParams(d, 1, 0, 100, 82);
	process(d); process(d);
	CHECK(d->earSafety.currentEstimatedDba < 84, "auto guard holds %.1f dBA", d->earSafety.currentEstimatedDba);
	drop(d);
}

static void reverbs(void)
{
	puts("engine reverb");
	const int presets[] = { 20, 19, 0, 1, 2, 4, 5, 7, 8, 9, 11, 15, 16, 17, 18, 0, 20, 5 };
	JamesDSPLib *d = make();
	int bad = 0;
	for (unsigned i = 0; i < sizeof(presets) / sizeof(presets[0]); i++)
	{
		Reverb_SetParam(d, presets[i]);
		ReverbEnable(d);
		music();
		process(d);
		if (!allFinite() || rms(out) < 0.01 || difference() < 0.001) { printf("         preset %d: rms %.4f\n", presets[i], rms(out)); bad++; }
		ReverbDisable(d);
	}
	CHECK(!bad, "every preset gives a finite, audible reverb, switching both ways");
	music();
	process(d);
	CHECK(difference() < 1e-4, "switched off again: transparent");
	drop(d);
}

static void scripts(const char *dir, int count, char **files)
{
	puts("LiveProg");
	JamesDSPLib *d = make();
	for (int i = 0; i < count; i++)
	{
		char path[1024];
		snprintf(path, sizeof(path), "%s/%s", dir, files[i]);
		char *code = slurp(path);
		const int r = code ? liveprog(d, code) : -99;
		music();
		if (r > 0) process(d);
		double peak = 0;
		if (r > 0) for (int k = 0; k < LEN * 2; k++) if (fabs(out[k]) > peak) peak = fabs(out[k]);
		CHECK(r > 0 && allFinite() && rms(out) > 0.005 && peak <= 1.5, "%s: result %d, rms %.3f, peak %.2f", files[i], r, r > 0 ? rms(out) : 0.0, peak);
		free(code);
		/* switching off frees the VM, as the app does between scripts */
		LiveProgRelease(d, 1);
	}
	char broken[] = "desc: broken\n@init\nx = 1;\n@sample\nspl0 = spl0 * (;\n";
	CHECK(liveprog(d, broken) <= 0, "a syntax error is reported");
	LiveProgDisable(d, 1);
	char nan[] = "desc: nan\n@init\nx = 0;\n@sample\nspl0 = sqrt(-1 - abs(spl0)) ; spl1 = log(-1);\n";
	const int r = liveprog(d, nan);
	music();
	process(d);
	int bad = 0;
	for (int k = 0; k < LEN * 2; k++) if (!isfinite(out[k])) bad++;
	CHECK(r > 0 && !bad && d->eel[1].invalid && !d->eel[1].enabled, "a script giving NaN is silenced and switched off");
	process(d);
	CHECK(difference() < 1e-4, "and the audio carries on untouched");
	LiveProgDisable(d, 1);
	drop(d);
}

static void allOff(void)
{
	puts("everything off");
	JamesDSPLib *d = make();
	VacuumTubeEnable(d); VacuumTubeDisable(d);
	VirtualBassEnable(d); VirtualBassDisable(d);
	CompressorEnable(d, 1); CompressorDisable(d);
	DynamicLoudnessEnable(d); DynamicLoudnessDisable(d);
	EarSafetyEnable(d); EarSafetyDisable(d);
	Reverb_SetParam(d, 5); ReverbDisable(d);
	music();
	process(d);
	CHECK(difference() < 1e-4, "transparent after every effect was on once (error %.1e)", difference());
	drop(d);
}

#include "fx_script_test.h"

/* arguments: DDC directory, script directory, script file names */
int main(int argc, char **argv)
{
	if (argc < 3) return 2;
	JamesDSPGlobalMemoryAllocation();
	allOff();
	tube();
	virtualBass();
	compander();
	ddc(argv[1]);
	loudness();
	earSafety();
	reverbs();
	scripts(argv[2], argc - 3, argv + 3);
	newScripts(argv[2]);
	stack(argv[2], argc - 3, argv + 3);
	JamesDSPGlobalMemoryDeallocation();
	puts(failures ? "FAIL" : "PASS");
	return failures != 0;
}
