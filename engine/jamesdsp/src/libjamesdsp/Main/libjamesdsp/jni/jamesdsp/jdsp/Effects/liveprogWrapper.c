void NSEEL_HOSTSTUB_EnterMutex() { }
void NSEEL_HOSTSTUB_LeaveMutex() { }
#include "../jdsp_header.h"
static int LiveProgEnsureVM(JamesDSPLib *jdsp, LiveProg *pg)
{
	if (!pg->vm)
	{
		pg->vm = NSEEL_VM_alloc();
		if (!pg->vm)
			return 0;
		pg->vmFs = NSEEL_VM_regvar(pg->vm, "srate");
		if (pg->vmFs)
			*pg->vmFs = jdsp->fs;
		pg->input1 = NSEEL_VM_regvar(pg->vm, "spl0");
		pg->input2 = NSEEL_VM_regvar(pg->vm, "spl1");
	}
	return 1;
}
static void LiveProgFree(LiveProg *pg)
{
	pg->enabled = 0;
	pg->invalid = 0;
	pg->compileSucessfully = 0;
	if (pg->codehandleInit)
	{
		NSEEL_code_free(pg->codehandleInit);
		pg->codehandleInit = 0;
	}
	if (pg->codehandleProcess)
	{
		NSEEL_code_free(pg->codehandleProcess);
		pg->codehandleProcess = 0;
	}
	if (pg->vm)
	{
		NSEEL_VM_free(pg->vm);
		pg->vm = 0;
		pg->vmFs = 0;
		pg->input1 = 0;
		pg->input2 = 0;
	}
}
static LiveProg *LiveProgSlot(JamesDSPLib *jdsp, int slot)
{
	return slot >= 0 && slot < LIVEPROG_SLOTS ? &jdsp->eel[slot] : 0;
}
void LiveProgConstructor(JamesDSPLib *jdsp)
{
	// The VMs are allocated on first use (64 MiB of address space each), so an unused slot costs nothing
	memset(jdsp->eel, 0, sizeof(jdsp->eel));
	for (int i = 0; i < LIVEPROG_SLOTS; i++)
		jdsp->eel[i].active = 1;
}
void LiveProgDestructor(JamesDSPLib *jdsp)
{
	for (int i = 0; i < LIVEPROG_SLOTS; i++)
		LiveProgFree(&jdsp->eel[i]);
}
void LiveProgRelease(JamesDSPLib *jdsp, int slot)
{
	LiveProg *pg = LiveProgSlot(jdsp, slot);
	if (!pg)
		return;
	jdsp_lock(jdsp);
	LiveProgFree(pg);
	jdsp_unlock(jdsp);
}
void LiveProgEnable(JamesDSPLib *jdsp, int slot)
{
	LiveProg *pg = LiveProgSlot(jdsp, slot);
	if (!pg)
		return;
	jdsp_lock(jdsp);
	if (pg->vm && pg->vmFs)
		*pg->vmFs = jdsp->fs;
	pg->enabled = 1;
	jdsp_unlock(jdsp);
}
void LiveProgDisable(JamesDSPLib *jdsp, int slot)
{
	LiveProg *pg = LiveProgSlot(jdsp, slot);
	if (!pg)
		return;
	jdsp_lock(jdsp);
	pg->enabled = 0;
	jdsp_unlock(jdsp);
}
static int LiveProgLoadCode(JamesDSPLib *jdsp, LiveProg *pg, char *codeTextInit, char *codeTextProcess)
{
	// A new VM each time: its memory comes zeroed from the system, and pages a script never touches stay unused
	const int enabled = pg->enabled;
	LiveProgFree(pg);
	pg->enabled = enabled;
	if (!LiveProgEnsureVM(jdsp, pg))
		return -1;
	compileContext *ctx = (compileContext*)pg->vm;
	ctx->functions_common = 0;
	pg->codehandleInit = NSEEL_code_compile_ex(pg->vm, codeTextInit, 0, 1);
	if (!pg->codehandleInit)
		return -1;
	NSEEL_code_execute(pg->codehandleInit);
	pg->codehandleProcess = NSEEL_code_compile(pg->vm, codeTextProcess, 0);
	if (!pg->codehandleProcess)
		return -3;
	pg->compileSucessfully = 1;
	return 1;
}
const char* checkErrorCode(int errCode)
{
	switch (errCode)
	{
	case 0:
		return "@init section not found";
	case -1:
		return "Syntax error at @init section";
	case -2:
		return "@sample section not found";
	case -3:
		return "Syntax error at @sample section";
	default:
		return "No syntax errors detected";
	}
}
int LiveProgStringParser(JamesDSPLib *jdsp, int slot, char *eelCode)
{
	LiveProg *pg = LiveProgSlot(jdsp, slot);
	if (!pg)
		return 0;
	jdsp_lock(jdsp);
	long long strLen = (long long)strlen(eelCode);
	const char *initSegment = strstr(eelCode, "@init");
	if (!initSegment)
	{
		jdsp_unlock(jdsp);
		return 0;
	}
	else
		initSegment += 6;
	const char *processSegment = strstr(eelCode, "@sample");
	if (!processSegment)
	{
		jdsp_unlock(jdsp);
		return -2;
	}
	else
		processSegment += 8;
	char *codeTextInit = (char*)malloc(strLen * sizeof(char));
	char *codeTextProcess = (char*)malloc(strLen * sizeof(char));
	memset(codeTextInit, 0, strLen * sizeof(char));
	memset(codeTextProcess, 0, strLen * sizeof(char));
	int errorMsg = 1;
	if (initSegment && processSegment)
	{
		if (initSegment < processSegment)
		{
			long long cpyLen = processSegment - initSegment - (8 + 1);
			if (cpyLen > 0)
				strncpy(codeTextInit, initSegment, cpyLen);
			if (processSegment - eelCode < strLen)
			{
				strcpy(codeTextProcess, processSegment);
			}
			errorMsg = LiveProgLoadCode(jdsp, pg, codeTextInit, codeTextProcess);
		}
		else
		{
			strcpy(codeTextInit, initSegment);
			long long cpyLen = initSegment - processSegment - (6 + 1);
			if (cpyLen > 0)
				strncpy(codeTextProcess, processSegment, cpyLen);
			errorMsg = LiveProgLoadCode(jdsp, pg, codeTextInit, codeTextProcess);
		}
	}
	free(codeTextInit);
	free(codeTextProcess);
	jdsp_unlock(jdsp);
	return errorMsg;
}
static void LiveProgRun(JamesDSPLib *jdsp, LiveProg *eel, size_t n)
{
	for (size_t i = 0; i < n; i++)
	{
		*eel->input1 = jdsp->tmpBuffer[0][i];
		*eel->input2 = jdsp->tmpBuffer[1][i];
		NSEEL_code_execute(eel->codehandleProcess);
		// A script giving NaN, inf or an absurd level is switched off at once: the sample is silenced, the rest of
		// the block passes it by and nothing downstream keeps the value in its history. Other slots carry on.
		const float y1 = (float)*eel->input1;
		const float y2 = (float)*eel->input2;
		if (!(fabsf(y1) <= 1000.0f) || !(fabsf(y2) <= 1000.0f))
		{
			jdsp->tmpBuffer[0][i] = 0;
			jdsp->tmpBuffer[1][i] = 0;
			eel->enabled = 0;
			eel->invalid = 1;
			return;
		}
		jdsp->tmpBuffer[0][i] = y1;
		jdsp->tmpBuffer[1][i] = y2;
	}
}
void LiveProgProcess(JamesDSPLib *jdsp, size_t n)
{
	for (int s = 0; s < LIVEPROG_SLOTS; s++)
	{
		LiveProg *eel = &jdsp->eel[s];
		if (eel->enabled && eel->vm && eel->compileSucessfully && eel->active && eel->codehandleProcess && eel->input1 && eel->input2)
			LiveProgRun(jdsp, eel, n);
	}
}
