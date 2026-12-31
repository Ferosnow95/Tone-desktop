// Stands in for dsp/include/DfxDsp.h in the Linux test build: the engine files built there need only this type.
#pragma once

class DfxDsp;
typedef void (*DfxDspPostProcessFn)(float* samples, int num_sample_sets, int num_channels, int sample_rate, void* user);
