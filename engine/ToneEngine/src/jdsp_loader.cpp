#include "jdsp_loader.h"

#include <windows.h>

#include <string>

namespace tone {

const JdspApi* LoadJdsp()
{
    static JdspApi api;
    static const bool loaded = [] {
        HMODULE self = nullptr;
        if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                                reinterpret_cast<LPCWSTR>(&LoadJdsp), &self)) {
            return false;
        }
        std::wstring path(32768, L'\0');
        const DWORD length = GetModuleFileNameW(self, path.data(), static_cast<DWORD>(path.size()));
        if (length == 0 || length >= path.size()) return false;
        path.resize(length);
        path.resize(path.find_last_of(L'\\') + 1);
        path += L"jamesdsp.dll";
        const HMODULE library = LoadLibraryExW(path.c_str(), nullptr,
                                               LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!library) return false;
        bool complete = true;
#define TONE_JDSP_RESOLVE(name)                                                                     \
    api.name = reinterpret_cast<decltype(api.name)>(GetProcAddress(library, "tone_jdsp_" #name));    \
    complete = complete && api.name != nullptr;
        TONE_JDSP_FUNCTIONS(TONE_JDSP_RESOLVE)
#undef TONE_JDSP_RESOLVE
        return complete;
    }();
    return loaded ? &api : nullptr;
}

}  // namespace tone
