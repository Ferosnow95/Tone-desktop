/* Checks of Tone's own scripts and of the script stack. Included by fx_host_test.c, after its helpers.
 * The scripts are run through LiveProgProcess directly, so the output limiter cannot hide a level problem. */
#include <time.h>
#if defined(__SSE__)
#include <xmmintrin.h>
#endif

#define BLOCK 128

typedef struct { float *l, *r; int n; } Sig;

static Sig sigNew(int n) { Sig s = { (float *)calloc((size_t)n, sizeof(float)), (float *)calloc((size_t)n, sizeof(float)), n }; return s; }
static void sigFree(Sig s) { free(s.l); free(s.r); }
static Sig sigCopy(Sig a) { Sig s = sigNew(a.n); memcpy(s.l, a.l, sizeof(float) * (size_t)a.n); memcpy(s.r, a.r, sizeof(float) * (size_t)a.n); return s; }

static double rnd(unsigned *s) { *s = *s * 1103515245u + 12345u; return ((*s >> 8) & 0xffff) / 32768.0 - 1.0; }
static void scaleTo(Sig s, double peak)
{
	double m = 1e-12;
	for (int i = 0; i < s.n; i++) { if (fabs(s.l[i]) > m) m = fabs(s.l[i]); if (fabs(s.r[i]) > m) m = fabs(s.r[i]); }
	for (int i = 0; i < s.n; i++) { s.l[i] = (float)(s.l[i] * peak / m); s.r[i] = (float)(s.r[i] * peak / m); }
}
/* pink noise (Paul Kellet's filter); the channels are independent unless same is set */
static Sig pink(int n, int same, double peak)
{
	Sig s = sigNew(n);
	unsigned seed[2] = { 7, 1234567 };
	double b[2][7] = { { 0 } };
	for (int i = 0; i < n; i++)
		for (int c = 0; c < 2; c++)
		{
			const double w = rnd(&seed[c]);
			double *p = b[c];
			p[0] = 0.99886 * p[0] + w * 0.0555179; p[1] = 0.99332 * p[1] + w * 0.0750759; p[2] = 0.96900 * p[2] + w * 0.1538520;
			p[3] = 0.86650 * p[3] + w * 0.3104856; p[4] = 0.55000 * p[4] + w * 0.5329522; p[5] = -0.7616 * p[5] - w * 0.0168980;
			(c ? s.r : s.l)[i] = (float)(p[0] + p[1] + p[2] + p[3] + p[4] + p[5] + p[6] + w * 0.5362);
			p[6] = w * 0.115926;
		}
	/* nothing below hearing: a second order high pass at 20 Hz */
	for (int c = 0; c < 2; c++)
	{
		float *x = c ? s.r : s.l;
		const double w = 2 * PI * 20.0 / 48000, al = sin(w) / sqrt(2.0), a0 = 1 + al, b0 = (1 + cos(w)) / 2 / a0, a1 = -2 * cos(w) / a0, a2 = (1 - al) / a0;
		double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
		for (int i = 0; i < n; i++)
		{
			const double y = b0 * (x[i] - 2 * x1 + x2) - a1 * y1 - a2 * y2;
			x2 = x1; x1 = x[i]; y2 = y1; y1 = y; x[i] = (float)y;
		}
	}
	if (same) memcpy(s.r, s.l, sizeof(float) * (size_t)n);
	scaleTo(s, peak);
	return s;
}
static Sig tone(int n, int fs, double f, double al, double ar, int square)
{
	Sig s = sigNew(n);
	for (int i = 0; i < n; i++)
	{
		double v = sin(2 * PI * f * i / fs);
		if (square) v = v >= 0 ? 1 : -1;
		s.l[i] = (float)(al * v);
		s.r[i] = (float)(ar * v);
	}
	return s;
}
/* clicks and short full-level bursts every quarter second */
static Sig clicks(int n, int fs, double peak)
{
	Sig s = sigNew(n);
	unsigned seed = 3;
	for (int i = 0; i < n; i++)
	{
		const int p = i % (fs / 4);
		const double v = p == 0 ? peak : p > fs / 8 && p < fs / 8 + fs / 50 ? peak * rnd(&seed) : 0.02 * rnd(&seed);
		s.l[i] = s.r[i] = (float)v;
	}
	return s;
}

static JamesDSPLib *engine(int fs)
{
	JamesDSPLib *d = (JamesDSPLib *)calloc(1, sizeof(JamesDSPLib));
	JamesDSPInit(d, BLOCK, (float)fs);
	return d;
}
/* the script stack alone, in place */
static void run(JamesDSPLib *d, Sig s)
{
	for (int at = 0; at < s.n; at += BLOCK)
	{
		const int n = s.n - at < BLOCK ? s.n - at : BLOCK;
		memcpy(d->tmpBuffer[0], s.l + at, sizeof(float) * (size_t)n);
		memcpy(d->tmpBuffer[1], s.r + at, sizeof(float) * (size_t)n);
		LiveProgProcess(d, (size_t)n);
		memcpy(s.l + at, d->tmpBuffer[0], sizeof(float) * (size_t)n);
		memcpy(s.r + at, d->tmpBuffer[1], sizeof(float) * (size_t)n);
	}
}

/* writes a value into the script's "name = value;" line, as the app does */
static char *withParam(const char *code, const char *name, double value)
{
	char key[64];
	snprintf(key, sizeof(key), "\n%s = ", name);
	const char *at = strstr(code, key);
	if (!at) { printf("  FAIL no assignment for %s\n", name); failures++; return strdup(code); }
	const char *start = at + strlen(key), *end = strchr(start, ';');
	char *out = (char *)malloc(strlen(code) + 32);
	sprintf(out, "%.*s%g%s", (int)(start - code), code, value, end);
	return out;
}
typedef struct { char name[32]; double def, min, max; } Param;
static int params(const char *code, Param *p, int room)
{
	int n = 0;
	for (const char *line = code; line && n < room; line = strchr(line, '\n') ? strchr(line, '\n') + 1 : 0)
		if (sscanf(line, "%31[a-zA-Z0-9_]:%lf<%lf,%lf", p[n].name, &p[n].def, &p[n].min, &p[n].max) == 4) n++;
	return n;
}

/* loads code into a slot and switches it on */
static int slotLoad(JamesDSPLib *d, int slot, const char *code)
{
	char *copy = strdup(code);
	LiveProgDisable(d, slot);
	const int r = LiveProgStringParser(d, slot, copy);
	if (r > 0) LiveProgEnable(d, slot);
	else printf("         error: %s / %s\n", checkErrorCode(r), d->eel[slot].vm ? NSEEL_code_getcodeerror(d->eel[slot].vm) : "");
	free(copy);
	return r;
}
static Sig through(const char *code, int fs, Sig in)
{
	JamesDSPLib *d = engine(fs);
	Sig out = sigCopy(in);
	if (slotLoad(d, 1, code) <= 0) failures++;
	run(d, out);
	JamesDSPFree(d); free(d);
	return out;
}

static double power(Sig s, int from, int to)
{
	double p = 0;
	for (int i = from; i < to; i++) p += (double)s.l[i] * s.l[i] + (double)s.r[i] * s.r[i];
	return p / (2.0 * (to - from));
}
static double peakOf(Sig s)
{
	double m = 0;
	for (int i = 0; i < s.n; i++)
	{
		if (!isfinite(s.l[i]) || !isfinite(s.r[i])) return INFINITY;
		if (fabs(s.l[i]) > m) m = fabs(s.l[i]);
		if (fabs(s.r[i]) > m) m = fabs(s.r[i]);
	}
	return m;
}
/* standing offset the output has beyond the input's own */
static double dcAdded(Sig out, Sig in, int from)
{
	double l = 0, r = 0;
	for (int i = from; i < out.n; i++) { l += (double)out.l[i] - in.l[i]; r += (double)out.r[i] - in.r[i]; }
	return fmax(fabs(l), fabs(r)) / (out.n - from);
}
/* amplitude of one frequency in samples [from, to) */
static double toneAmp(const float *b, int from, int to, int fs, double f)
{
	double re = 0, im = 0;
	const int n = to - from;
	for (int i = 0; i < n; i++)
	{
		const double w = 0.5 - 0.5 * cos(2 * PI * i / n);
		re += w * b[from + i] * cos(2 * PI * f * i / fs);
		im -= w * b[from + i] * sin(2 * PI * f * i / fs);
	}
	return 4.0 * sqrt(re * re + im * im) / n;
}
#define DB(x) (20 * log10((x) + 1e-12))

/* power spectrum averaged over half-overlapped windows of 8192 samples */
#define BINS 8192
static void fft(double *re, double *im, int n)
{
	for (int i = 1, j = 0; i < n; i++)
	{
		int bit = n >> 1;
		for (; j & bit; bit >>= 1) j ^= bit;
		j |= bit;
		if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
	}
	for (int len = 2; len <= n; len <<= 1)
		for (int i = 0; i < n; i += len)
			for (int k = 0; k < len / 2; k++)
			{
				const double a = -2 * PI * k / len, wr = cos(a), wi = sin(a);
				const double xr = re[i + k + len / 2] * wr - im[i + k + len / 2] * wi, xi = re[i + k + len / 2] * wi + im[i + k + len / 2] * wr;
				re[i + k + len / 2] = re[i + k] - xr; im[i + k + len / 2] = im[i + k] - xi;
				re[i + k] += xr; im[i + k] += xi;
			}
}
static double bandPower(const float *b, int from, int to, int fs, double lo, double hi)
{
	static double re[BINS], im[BINS];
	double sum = 0;
	int windows = 0;
	for (int at = from; at + BINS <= to; at += BINS / 2, windows++)
	{
		for (int i = 0; i < BINS; i++) { re[i] = b[at + i] * (0.5 - 0.5 * cos(2 * PI * i / BINS)); im[i] = 0; }
		fft(re, im, BINS);
		for (int k = (int)(lo * BINS / fs); k < (int)(hi * BINS / fs) && k <= BINS / 2; k++) sum += re[k] * re[k] + im[k] * im[k];
	}
	return windows ? sum / windows : 0;
}

/* level, peak and DC of one setting at one rate */
typedef struct { double level, peak, dc; } Limits;
static Limits limits(const char *code, int fs, int levelSeconds)
{
	Limits m = { 0, 0, 0 };
	JamesDSPLib *d = engine(fs);
	/* loudness: pink noise at an everyday level, independent and identical channels */
	for (int same = 0; same < 2; same++)
	{
		Sig in = pink(fs * (levelSeconds + 1), same, 0.5), out = sigCopy(in);
		if (slotLoad(d, 1, code) <= 0) failures++;
		run(d, out);
		const double db = 10 * log10(power(out, fs, out.n) / power(in, fs, in.n));
		if (fabs(db) > fabs(m.level)) m.level = db;
		sigFree(in); sigFree(out);
	}
	/* peaks: material at -3 dBFS */
	const double a = 0.7079;
	for (int k = 0; k < 9; k++)
	{
		const int n = fs * 3;
		Sig s = k == 0 ? pink(n, 0, a) : k == 1 ? clicks(n, fs, a) : k == 2 ? tone(n, fs, 40, a, a, 0) : k == 3 ? tone(n, fs, 100, a, a, 1)
			: k == 4 ? tone(n, fs, 1000, a, a, 0) : k == 5 ? tone(n, fs, 7000, a, a, 0) : k == 6 ? tone(n, fs, 100, a, -a, 0)
			: k == 7 ? tone(n, fs, 80, a, a, 0) : pink(n, 1, a);
		Sig before = sigCopy(s);
		if (slotLoad(d, 1, code) <= 0) failures++;
		run(d, s);
		m.peak = fmax(m.peak, peakOf(s));
		/* offsets are looked for on the steady tones: over noise the mean moves with any phase shift */
		if (k >= 2 && k <= 7) m.dc = fmax(m.dc, dcAdded(s, before, fs));
		sigFree(s); sigFree(before);
	}
	JamesDSPFree(d); free(d);
	return m;
}

static const char *NEW_SCRIPTS[] = { "deesser", "bassMono", "transient", "tape", "vinyl", "rotate8d", "tremolo", "air" };
static char *scriptText(const char *dir, const char *name)
{
	char path[1024];
	snprintf(path, sizeof(path), "%s/%s.eel", dir, name);
	char *code = slurp(path);
	if (!code) { printf("  FAIL cannot read %s\n", path); exit(1); }
	return code;
}

static void limitSweep(const char *dir)
{
	puts("new scripts: level on pink noise, peak for -3 dBFS input, DC; defaults and both ends of every parameter");
	for (int i = 0; i < 8; i++)
	{
		char *code = scriptText(dir, NEW_SCRIPTS[i]);
		Param p[8];
		const int np = params(code, p, 8);
		const int levelSeconds = i == 5 ? 30 : 6;
		for (int rate = 0; rate < 2; rate++)
		{
			const int fs = rate ? 48000 : 44100;
			const Limits def = limits(code, fs, i == 5 ? 10 : levelSeconds);
			CHECK(fabs(def.level) <= 1.0 && def.peak <= 1.0 && def.dc < 2e-3, "%-9s %d defaults: level %+.2f dB, peak %.3f, DC %.5f",
				NEW_SCRIPTS[i], fs, def.level, def.peak, def.dc);
			double lo = 0, hi = 0, peak = 0, dc = 0;
			char loAt[64] = "", hiAt[64] = "";
			for (int k = 0; k < np; k++)
				for (int end = 0; end < 2; end++)
				{
					const double v = end ? p[k].max : p[k].min;
					char *set = withParam(code, p[k].name, v);
					/* a turn of 30 s is only heard whole over 30 s */
					const int seconds = i == 5 ? (strcmp(p[k].name, "speed") ? 10 : (int)v) : levelSeconds;
					const Limits m = limits(set, fs, seconds);
					if (m.level < lo) { lo = m.level; snprintf(loAt, sizeof(loAt), "%s=%g", p[k].name, v); }
					if (m.level > hi) { hi = m.level; snprintf(hiAt, sizeof(hiAt), "%s=%g", p[k].name, v); }
					peak = fmax(peak, m.peak); dc = fmax(dc, m.dc);
					free(set);
				}
			CHECK(peak <= 1.0 && dc < 2e-3, "%-9s %d ends: peak %.3f, DC %.5f", NEW_SCRIPTS[i], fs, peak, dc);
			/* Mono bass at its highest cutoff takes a touch more than 1 dB from channels that have nothing in common down
			 * there: half of that energy is difference, which is what it removes. */
			CHECK(lo >= (i == 1 ? -1.1 : -1.0) && hi <= 1.0, "%-9s %d ends: level %+.2f dB (%s) to %+.2f dB (%s)", NEW_SCRIPTS[i], fs, lo, loAt, hi, hiAt);
		}
		free(code);
	}
}

static void deesserEffect(const char *dir, int fs)
{
	char *code = scriptText(dir, "deesser");
	const int n = fs * 4, period = fs / 2;
	Sig in = sigNew(n);
	for (int i = 0; i < n; i++)
	{
		double v = 0.2 * sin(2 * PI * 500.0 * i / fs);
		if (i % period < period / 2) v += 0.3 * sin(2 * PI * 7000.0 * i / fs);
		in.l[i] = in.r[i] = (float)v;
	}
	Sig out = through(code, fs, in);
	const int from = period * 4 + period / 8, to = period * 4 + period * 3 / 8;
	const double burst = DB(toneAmp(out.l, from, to, fs, 7000) / toneAmp(in.l, from, to, fs, 7000));
	const double low = DB(toneAmp(out.l, from, to, fs, 500) / toneAmp(in.l, from, to, fs, 500));
	const double quiet = DB(toneAmp(out.l, from + period / 2, to + period / 2, fs, 500) / toneAmp(in.l, from + period / 2, to + period / 2, fs, 500));
	CHECK(burst < -4 && fabs(low) < 0.2 && fabs(quiet) < 0.2, "de-esser %d: 7 kHz burst %+.1f dB, 500 Hz %+.3f dB during it, %+.3f dB after", fs, burst, low, quiet);
	sigFree(in); sigFree(out); free(code);
}

static void bassMonoEffect(const char *dir, int fs)
{
	char *code = scriptText(dir, "bassMono");
	double side[2];
	for (int k = 0; k < 2; k++)
	{
		const double f = k ? 1000 : 50;
		Sig in = tone(fs * 2, fs, f, 0.3, -0.3, 0), out = through(code, fs, in);
		side[k] = DB(toneAmp(out.l, fs, fs * 2, fs, f) / 0.3);
		sigFree(in); sigFree(out);
	}
	double worst = 0;
	const double freqs[] = { 30, 50, 80, 100, 120, 140, 180, 250, 500, 1000, 5000, 12000 };
	for (unsigned k = 0; k < sizeof(freqs) / sizeof(freqs[0]); k++)
	{
		Sig in = tone(fs * 2, fs, freqs[k], 0.3, 0.3, 0), out = through(code, fs, in);
		const double db = DB(toneAmp(out.l, fs, fs * 2, fs, freqs[k]) / 0.3);
		if (fabs(db) > fabs(worst)) worst = db;
		sigFree(in); sigFree(out);
	}
	CHECK(side[0] < -24 && fabs(side[1]) < 0.5 && fabs(worst) < 0.5, "mono bass %d: side at 50 Hz %+.1f dB, at 1 kHz %+.2f dB; centre flat within %.3f dB", fs, side[0], side[1], fabs(worst));
	free(code);
}

static double crest(Sig s, int from) { double m = 0; for (int i = from; i < s.n; i++) if (fabs(s.l[i]) > m) m = fabs(s.l[i]); return DB(m) - 10 * log10(power(s, from, s.n)); }
static void punchEffect(const char *dir, int fs)
{
	char *code = scriptText(dir, "transient");
	/* drum-like hits: a 2 ms rise and a decaying tone */
	Sig in = sigNew(fs * 4);
	for (int i = 0; i < in.n; i++)
	{
		const double t = (i % (fs / 2)) / (double)fs;
		const double env = fmin(1, t / 0.002) * (0.08 + 0.92 * exp(-t / 0.06));
		in.l[i] = in.r[i] = (float)(0.2 * env * sin(2 * PI * 220.0 * i / fs));
	}
	double c[3];
	for (int k = 0; k < 3; k++)
	{
		char *set = withParam(code, "attack", (k - 1) * 100);
		Sig out = through(set, fs, in);
		c[k] = crest(out, fs);
		sigFree(out); free(set);
	}
	Sig loud = through(code, fs, in), quietIn = sigCopy(in);
	for (int i = 0; i < in.n; i++) { quietIn.l[i] *= 0.1f; quietIn.r[i] *= 0.1f; }
	Sig quiet = through(code, fs, quietIn);
	const double drift = 10 * log10(power(quiet, fs, quiet.n) * 100 / power(loud, fs, loud.n));
	CHECK(c[2] > c[1] + 1 && c[0] < c[1] - 1 && fabs(drift) < 0.3, "punch %d: crest %.1f dB at -100, %.1f at 0, %.1f at +100; 20 dB quieter input differs by %.2f dB", fs, c[0], c[1], c[2], drift);
	for (int k = 0; k < 2; k++)
	{
		char *a = withParam(code, "attack", 0), *set = withParam(a, "sustain", k ? 100 : -100);
		Sig out = through(set, fs, in);
		const int from = fs * 2 + fs * 3 / 20, to = fs * 2 + fs * 7 / 20;
		const double tailDb = DB(toneAmp(out.l, from, to, fs, 220) / toneAmp(in.l, from, to, fs, 220));
		CHECK(k ? tailDb > 1 : tailDb < -1, "punch %d: sustain %+d moves the tail by %+.1f dB", fs, k ? 100 : -100, tailDb);
		sigFree(out); free(set); free(a);
	}
	sigFree(in); sigFree(loud); sigFree(quietIn); sigFree(quiet); free(code);
}

static void tapeEffect(const char *dir, int fs)
{
	char *code = scriptText(dir, "tape");
	char *still = withParam(code, "wobble", 0);
	double thd[3];
	const int drives[] = { 0, 35, 100 };
	Sig in = tone(fs * 2, fs, 1000, 0.5, 0.5, 0);
	for (int k = 0; k < 3; k++)
	{
		char *set = withParam(still, "drive", drives[k]);
		Sig out = through(set, fs, in);
		const double f = toneAmp(out.l, fs, fs * 2, fs, 1000);
		thd[k] = 100 * sqrt(pow(toneAmp(out.l, fs, fs * 2, fs, 2000), 2) + pow(toneAmp(out.l, fs, fs * 2, fs, 3000), 2) + pow(toneAmp(out.l, fs, fs * 2, fs, 5000), 2)) / f;
		sigFree(out); free(set);
	}
	CHECK(thd[0] < thd[1] && thd[1] < thd[2], "tape %d: distortion of a -6 dBFS tone %.2f %% at drive 0, %.2f %% at 35, %.2f %% at 100", fs, thd[0], thd[1], thd[2]);
	sigFree(in); free(still); free(code);
}

static void rotateEffect(const char *dir, int fs)
{
	char *code = scriptText(dir, "rotate8d");
	const int speeds[] = { 4, 10 };
	for (int k = 0; k < 2; k++)
	{
		char *set = withParam(code, "speed", speeds[k]);
		Sig in = tone(fs * speeds[k] * 3, fs, 500, 0.3, 0.3, 0), out = through(set, fs, in);
		/* the difference of the ears in 50 ms steps, its rising crossings and the sum */
		const int w = fs / 20;
		double prev = 0, first = -1, last = -1, lo = 1e9, hi = 0, most = 0;
		int crossings = 0;
		for (int at = w; at + w <= out.n; at += w)
		{
			double l = 0, r = 0;
			for (int i = at; i < at + w; i++) { l += (double)out.l[i] * out.l[i]; r += (double)out.r[i] * out.r[i]; }
			const double diff = 10 * log10(r / l), sum = 10 * log10((l + r) / w);
			if (sum < lo) lo = sum;
			if (at == w || sum > hi) hi = sum;
			if (fabs(diff) > most) most = fabs(diff);
			if (prev < 0 && diff >= 0 && at > w) { const double t = at - w * diff / (diff - prev); if (first < 0) first = t; else crossings++; last = t; }
			prev = diff;
		}
		const double period = crossings ? (last - first) / crossings / fs : 0;
		CHECK(most > 5 && fabs(period - speeds[k]) < 0.1 && hi - lo < 0.5, "8D %d: ears differ by up to %.1f dB every %.2f s (set %d), their sum moves %.2f dB", fs, most, period, speeds[k], hi - lo);
		sigFree(in); sigFree(out); free(set);
	}
	free(code);
}

static void airEffect(const char *dir, int fs)
{
	char *code = scriptText(dir, "air");
	Sig in = pink(fs * 4, 0, 0.5), out = through(code, fs, in), add = sigCopy(out);
	for (int i = 0; i < in.n; i++) add.l[i] -= in.l[i];
	const double above = bandPower(add.l, fs, add.n, fs, 5000, fs / 2), below = bandPower(add.l, fs, add.n, fs, 20, 5000);
	const double share = 10 * log10(above / bandPower(in.l, fs, in.n, fs, 5000, fs / 2));
	CHECK(10 * log10(above / below) > 20 && share > -40, "air %d: what it adds is %.0f dB stronger above 5 kHz than below, %.1f dB under the input's own top", fs, 10 * log10(above / below), -share);
	sigFree(in); sigFree(out); sigFree(add);
	/* tones whose harmonic would pass half the sample rate must not come back down */
	double worst = -200;
	for (double f = 9000; f <= 20000; f += 500)
	{
		Sig t = tone(fs * 2, fs, f, 0.5, 0.5, 0), o = through(code, fs, t);
		for (int i = 0; i < t.n; i++) o.l[i] -= t.l[i];
		double folded = fmod(2 * f, fs);
		if (folded > fs / 2) folded = fs - folded;
		if (2 * f > fs / 2 && fabs(folded - f) > 100)
		{
			const double db = DB(toneAmp(o.l, fs, fs * 2, fs, folded) / 0.5);
			if (db > worst) worst = db;
		}
		sigFree(t); sigFree(o);
	}
	CHECK(worst < -60, "air %d: folded-back harmonics at most %.0f dB under the tone", fs, -worst);
	free(code);
}

static void tremoloEffect(const char *dir, int fs)
{
	char *code = scriptText(dir, "tremolo");
	for (int mode = 0; mode < 2; mode++)
	{
		char *set = withParam(code, "mode", mode);
		Sig in = tone(fs * 3, fs, 1000, 0.2, 0.2, 0), out = through(set, fs, in);
		/* levels in 5 ms steps over two periods of the default 4 Hz */
		const int w = fs / 200;
		double lo = 1e9, hi = -1e9, opposite = 0;
		for (int at = fs; at + w <= fs + fs / 2; at += w)
		{
			double l = 0, r = 0;
			for (int i = at; i < at + w; i++) { l += (double)out.l[i] * out.l[i]; r += (double)out.r[i] * out.r[i]; }
			const double dl = 10 * log10(l / w), dr = 10 * log10(r / w);
			if (dl < lo) lo = dl;
			if (dl > hi) hi = dl;
			if (fabs(dl - dr) > opposite) opposite = fabs(dl - dr);
		}
		CHECK(hi - lo > 3 && (mode ? opposite > 3 : opposite < 0.01), "%s %d: level swings %.1f dB, ears differ by %.1f dB", mode ? "auto-pan" : "tremolo", fs, hi - lo, opposite);
		sigFree(in); sigFree(out); free(set);
	}
	/* the square shape must not click: no step larger than the tone itself takes */
	char *sq = withParam(code, "shape", 2), *deep = withParam(sq, "depth", 100);
	Sig in = tone(fs * 2, fs, 100, 0.3, 0.3, 0), out = through(deep, fs, in);
	double step = 0;
	for (int i = fs; i < out.n; i++) if (fabs(out.l[i] - out.l[i - 1]) > step) step = fabs(out.l[i] - out.l[i - 1]);
	CHECK(step < 0.012, "square shape %d: largest step %.4f (the tone alone %.4f)", fs, step, 0.3 * 2 * PI * 100 / fs);
	sigFree(in); sigFree(out); free(sq); free(deep); free(code);
}

static void vinylEffect(const char *dir, int fs)
{
	char *code = scriptText(dir, "vinyl");
	Sig silent = sigNew(fs * 4), noise = through(code, fs, silent);
	const double level = 10 * log10(power(noise, fs, noise.n) + 1e-20), peak = DB(peakOf(noise));
	CHECK(level > -80 && level < -45 && peak < -20, "vinyl %d: its own noise is %.0f dBFS, ticks up to %.0f dBFS", fs, level, peak);
	char *off = withParam(code, "crackle", 0), *off2 = withParam(off, "wear", 0), *flat = withParam(off2, "wobble", 0);
	Sig none = through(flat, fs, silent);
	CHECK(peakOf(none) < 1e-6, "vinyl %d: crackle and wear at 0 leave silence silent", fs);
	Sig in = tone(fs * 2, fs, 60, 0.3, -0.3, 0), out = through(code, fs, in);
	char *steady = withParam(code, "wobble", 0);
	Sig hi = tone(fs * 2, fs, 2000, 0.3, -0.3, 0), hiOut = through(steady, fs, hi);
	free(steady);
	const double low = DB(toneAmp(out.l, fs, fs * 2, fs, 60) / 0.3), mid = DB(toneAmp(hiOut.l, fs, fs * 2, fs, 2000) / 0.3);
	CHECK(low < -6 && mid > -1.5, "vinyl %d: side at 60 Hz %+.1f dB, at 2 kHz %+.1f dB", fs, low, mid);
	sigFree(silent); sigFree(noise); sigFree(none); sigFree(in); sigFree(out); sigFree(hi); sigFree(hiOut);
	free(code); free(off); free(off2); free(flat);
}

/* after sound stops, no filter may be left working on denormal numbers (the phone flushes them, this host does not) */
static void denormals(const char *dir)
{
#if defined(__SSE__)
	for (int i = 0; i < 8; i++)
	{
		char *code = scriptText(dir, NEW_SCRIPTS[i]);
		JamesDSPLib *d = engine(48000);
		slotLoad(d, 1, code);
		Sig s = pink(48000, 0, 0.5), quiet = sigNew(48000 * 20);
		run(d, s);
		_mm_setcsr(_mm_getcsr() & ~0x3fu);
		run(d, quiet);
		const unsigned flags = _mm_getcsr() & 0x12u; /* denormal operand, underflow */
		CHECK(!flags, "%s: no denormals in 20 s of silence", NEW_SCRIPTS[i]);
		sigFree(s); sigFree(quiet); JamesDSPFree(d); free(d); free(code);
	}
#else
	(void)dir;
	puts("         denormal check needs x86");
#endif
}

static void newScripts(const char *dir)
{
	limitSweep(dir);
	puts("new scripts: what each one does");
	for (int rate = 0; rate < 2; rate++)
	{
		const int fs = rate ? 48000 : 44100;
		deesserEffect(dir, fs); bassMonoEffect(dir, fs); punchEffect(dir, fs); tapeEffect(dir, fs);
		rotateEffect(dir, fs); airEffect(dir, fs); tremoloEffect(dir, fs); vinylEffect(dir, fs);
	}
	denormals(dir);
}

/* ------------------------------------------------------------ the stack */

static const char *gain(double g)
{
	static char code[4][128];
	static int k;
	k = (k + 1) % 4;
	snprintf(code[k], sizeof(code[k]), "desc: g\n@init\nx = 0;\n@sample\nspl0 *= %g; spl1 *= %g;\n", g, g);
	return code[k];
}
static float one(JamesDSPLib *d, float v)
{
	Sig s = sigNew(BLOCK);
	for (int i = 0; i < BLOCK; i++) s.l[i] = s.r[i] = v;
	run(d, s);
	const float r = s.l[BLOCK - 1];
	sigFree(s);
	return r;
}
static double seconds(void) { struct timespec t; clock_gettime(CLOCK_MONOTONIC, &t); return t.tv_sec + t.tv_nsec * 1e-9; }

static void stack(const char *dir, int count, char **files)
{
	puts("script stack");
	JamesDSPLib *d = engine(48000);
	slotLoad(d, 1, gain(0.5)); slotLoad(d, 2, gain(0.5)); slotLoad(d, 3, gain(3));
	CHECK(fabsf(one(d, 0.4f) - 0.3f) < 1e-6, "three gains multiply");
	const char *add = "desc: a\n@init\nx = 0;\n@sample\nspl0 += 0.2; spl1 += 0.2;\n";
	slotLoad(d, 1, add); slotLoad(d, 2, gain(0.5)); LiveProgRelease(d, 3);
	const float ab = one(d, 0.4f);
	slotLoad(d, 1, gain(0.5)); slotLoad(d, 2, add);
	const float ba = one(d, 0.4f);
	CHECK(fabsf(ab - 0.3f) < 1e-6 && fabsf(ba - 0.4f) < 1e-6, "order matters: add then halve %.2f, halve then add %.2f", ab, ba);
	/* slot 2 alone recompiled: slot 1 keeps its state */
	const char *counter = "desc: c\n@init\nn = 0;\n@sample\nn += 1; spl0 = n; spl1 = n;\n";
	slotLoad(d, 1, counter); LiveProgRelease(d, 2);
	one(d, 0);
	slotLoad(d, 2, gain(1));
	CHECK(one(d, 0) == 2 * BLOCK, "loading one slot leaves the others' state alone");
	slotLoad(d, 1, gain(0.5));
	slotLoad(d, 2, "desc: nan\n@init\nx = 0;\n@sample\nspl0 = log(-1); spl1 = spl0;\n");
	slotLoad(d, 3, gain(0.5));
	one(d, 0.4f);
	const float after = one(d, 0.4f);
	CHECK(fabsf(after - 0.1f) < 1e-6 && d->eel[2].invalid && !d->eel[2].enabled && d->eel[1].enabled && d->eel[3].enabled && !d->eel[1].invalid && !d->eel[3].invalid,
		"a NaN script in slot 2 is switched off alone; 1 and 3 carry on (%.2f)", after);
	CHECK(!d->eel[0].vm, "an unused slot has no VM");
	JamesDSPFree(d); free(d);

	/* Depth surround and three scripts at once sound like the four run one after another */
	const char *names[4] = { "depthsurround", "transient", "tape", "rotate8d" };
	Sig in = pink(48000 * 2, 0, 0.3), all = sigCopy(in), chain = sigCopy(in);
	d = engine(48000);
	for (int s = 0; s < 4; s++)
	{
		char *code = scriptText(dir, names[s]);
		CHECK(slotLoad(d, s, code) > 0, "slot %d loads %s", s, names[s]);
		Sig next = through(code, 48000, chain);
		sigFree(chain); chain = next;
		free(code);
	}
	run(d, all);
	double worst = 0;
	for (int i = 0; i < all.n; i++) worst = fmax(worst, fmax(fabs(all.l[i] - chain.l[i]), fabs(all.r[i] - chain.r[i])));
	CHECK(worst < 1e-6 && power(all, 0, all.n) > 1e-4, "Depth surround runs ahead of three scripts (difference from running them in turn %.1e)", worst);
	JamesDSPFree(d); free(d);
	sigFree(in); sigFree(all); sigFree(chain);

	/* create, load every slot, reload, destroy: run under AddressSanitizer for leaks */
	char *a = scriptText(dir, "tape"), *b = scriptText(dir, "air");
	for (int i = 0; i < 50; i++)
	{
		JamesDSPLib *t = engine(48000);
		for (int s = 0; s < 4; s++) slotLoad(t, s, s & 1 ? a : b);
		for (int s = 0; s < 4; s++) slotLoad(t, s, s & 1 ? b : a);
		one(t, 0.1f);
		JamesDSPFree(t); free(t);
	}
	free(a); free(b);
	CHECK(1, "50 engines with four slots created and destroyed");

	/* CPU: the three dearest scripts the app offers, after Depth surround */
	double cost[3] = { 0 };
	int which[3] = { -1, -1, -1 };
	Sig noise = pink(48000 * 5, 0, 0.5);
	for (int i = 0; i < count; i++)
	{
		if (!strcmp(files[i], "depthsurround.eel")) continue;
		char path[1024];
		snprintf(path, sizeof(path), "%s/%s", dir, files[i]);
		char *code = slurp(path);
		d = engine(48000);
		if (code && slotLoad(d, 1, code) > 0)
		{
			Sig s = sigCopy(noise);
			const double t0 = seconds();
			run(d, s);
			double t = (seconds() - t0) / 5.0;
			for (int k = 0, f = i; k < 3; k++)
				if (t > cost[k]) { const double c = cost[k]; const int w = which[k]; cost[k] = t; which[k] = f; t = c; f = w; }
			sigFree(s);
		}
		JamesDSPFree(d); free(d); free(code);
	}
	d = engine(48000);
	char *depth = scriptText(dir, "depthsurround");
	slotLoad(d, 0, depth);
	free(depth);
	for (int k = 0; k < 3; k++)
	{
		char path[1024];
		snprintf(path, sizeof(path), "%s/%s", dir, files[which[k]]);
		char *code = slurp(path);
		slotLoad(d, k + 1, code);
		free(code);
	}
	const double t0 = seconds();
	run(d, noise);
	const double share = (seconds() - t0) / 5.0;
	CHECK(share < 0.5, "CPU: Depth surround + %s, %s, %s take %.1f %% of real time on this host at 48 kHz", files[which[0]], files[which[1]], files[which[2]], 100 * share);
	JamesDSPFree(d); free(d);
	sigFree(noise);
}
