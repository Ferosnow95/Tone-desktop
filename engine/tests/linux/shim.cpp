// Loads libjamesdsp.so (path in TONE_JDSP) where ToneEngine.dll loads jamesdsp.dll.
#include "jdsp_loader.h"

#include <dlfcn.h>

#include <cstdlib>

namespace tone {

const JdspApi* LoadJdsp()
{
    static JdspApi api;
    static const bool loaded = [] {
        const char* path = std::getenv("TONE_JDSP");
        void* so = path ? dlopen(path, RTLD_NOW) : nullptr;
        if (!so) return false;
        bool complete = true;
#define TONE_JDSP_RESOLVE(name)                                                      \
    api.name = reinterpret_cast<decltype(api.name)>(dlsym(so, "tone_jdsp_" #name)); \
    complete = complete && api.name != nullptr;
        TONE_JDSP_FUNCTIONS(TONE_JDSP_RESOLVE)
#undef TONE_JDSP_RESOLVE
        return complete;
    }();
    return loaded ? &api : nullptr;
}

}  // namespace tone
