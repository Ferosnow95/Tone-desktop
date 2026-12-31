/* Host check of the native engine: transparency with every effect off, and per-channel pre-limiter peaks. */
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include "jdsp_header.h"

#define N 1024
#define BLOCKS 24

static float in[N * 2], out[N * 2], all_in[N * 2 * BLOCKS], all_out[N * 2 * BLOCKS];

static int run(JamesDSPLib *d, float ampL, float ampR, double *worst)
{
	for (int b = 0; b < BLOCKS; b++)
	{
		for (int i = 0; i < N; i++)
		{
			const double t = (b * N + i) * 2.0 * 3.141592653589793 * 997.0 / 48000.0;
			in[2 * i] = ampL * (float)sin(t);
			in[2 * i + 1] = ampR * (float)sin(t);
		}
		d->processFloatMultiplexd(d, in, out, N);
		for (int i = 0; i < N * 2; i++)
		{
			all_in[b * N * 2 + i] = in[i];
			all_out[b * N * 2 + i] = out[i];
		}
	}
	/* find the delay, then the largest sample error */
	double best = 1e9;
	for (int delay = 0; delay < 600; delay++)
	{
		double m = 0;
		for (int i = N * 2; i < N * (BLOCKS - 1) * 2; i++)
		{
			const double e = fabs(all_out[i + delay * 2] - all_in[i]);
			if (e > m) m = e;
		}
		if (m < best) best = m;
	}
	*worst = best;
	return 0;
}

static size_t slurp(const char *path, unsigned char **data)
{
	FILE *f = fopen(path, "rb");
	if (!f) return 0;
	fseek(f, 0, SEEK_END);
	const long n = ftell(f);
	rewind(f);
	*data = (unsigned char *)malloc((size_t)n);
	const size_t got = fread(*data, 1, (size_t)n, f);
	fclose(f);
	return got;
}

int main(int argc, char **argv)
{
	int failures = 0;
	double worst;
	JamesDSPGlobalMemoryAllocation();
	JamesDSPLib *d = (JamesDSPLib *)calloc(1, sizeof(JamesDSPLib));
	JamesDSPInit(d, 128, 48000);

	for (int truePeak = 0; truePeak < 2; truePeak++)
	{
		JLimiterSetTruePeak(d, truePeak);
		JLimiterSetCoefficients(d, -0.1, 60.0);
		d->preLimPeakL = d->preLimPeakR = 0.0f;
		run(d, 0.5f, 0.0f, &worst); /* settle the release envelope */
		d->preLimPeakL = d->preLimPeakR = 0.0f;
		run(d, 0.5f, 0.0f, &worst);
		printf("truePeak=%d left-only: error %.2e, pre-limiter L=%.4f R=%.4f\n", truePeak, worst, d->preLimPeakL, d->preLimPeakR);
		if (worst > 1e-4 || fabsf(d->preLimPeakL - 0.5f) > 1e-3f || d->preLimPeakR != 0.0f) failures++;
	}

	JamesDSPSetPostGain(d, 12.0);
	d->preLimPeakL = d->preLimPeakR = 0.0f;
	run(d, 0.1f, 0.5f, &worst);
	printf("post gain +12 dB: pre-limiter L=%.4f R=%.4f\n", d->preLimPeakL, d->preLimPeakR);
	if (fabsf(d->preLimPeakL - 0.3981f) > 2e-3f || d->preLimPeakR < 1.9f) failures++;

	JamesDSPSetPostGain(d, 0.0);
	JLimiterSetCoefficients(d, -0.1, 60.0);
	ArbitraryResponseEqualizerStringParser(d, (char *)"GraphicEQ: 25.0 -6.0; 1000.0 -6.0; 20000.0 -6.0; ");
	ArbitraryResponseEqualizerEnable(d, 1);
	d->preLimPeakL = d->preLimPeakR = 0.0f;
	for (int k = 0; k < 2; k++) { d->preLimPeakL = d->preLimPeakR = 0.0f; run(d, 0.5f, 0.5f, &worst); }
	printf("graphic EQ flat -6 dB: pre-limiter L=%.4f R=%.4f\n", d->preLimPeakL, d->preLimPeakR);
	if (fabsf(d->preLimPeakL - 0.2506f) > 0.01f) failures++;

	ArbitraryResponseEqualizerDisable(d);
	if (argc > 2)
	{
		unsigned char *a = NULL, *b = NULL;
		const size_t na = slurp(argv[1], &a), nb = slurp(argv[2], &b);
		JamesDSPSetBlobData(a, na, b, nb);
		free(a);
		free(b);
		for (int mode = 0; mode <= 6; mode++)
		{
			CrossfeedChangeMode(d, mode);
			CrossfeedEnable(d, 1);
			run(d, 0.3f, 0.0f, &worst);
			float right = 0.0f;
			int finite = 1;
			for (int i = 0; i < N * 2 * BLOCKS; i++) if (!isfinite(all_out[i])) finite = 0;
			for (int i = N * 2; i < N * 2 * BLOCKS; i += 2) if (fabsf(all_out[i + 1]) > right) right = fabsf(all_out[i + 1]);
			printf("crossfeed mode %d: left-only input reaches right at %.4f\n", mode, right);
			if (!finite || right < 1e-4f) failures++;
		}
		CrossfeedDisable(d);
		StereoEnhancementSetParam(d, 0.6f);
		StereoEnhancementEnable(d);
		run(d, 0.3f, 0.1f, &worst);
		for (int i = 0; i < N * 2 * BLOCKS; i++) if (!isfinite(all_out[i])) { failures++; break; }
		StereoEnhancementDisable(d);
		printf("stereo widening: finite\n");
	}

	JamesDSPFree(d);
	free(d);
	JamesDSPGlobalMemoryDeallocation();
	puts(failures ? "FAIL" : "PASS");
	return failures != 0;
}
