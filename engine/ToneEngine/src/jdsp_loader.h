#pragma once

#include "chain/jdsp_api.h"

namespace tone {

// Loads jamesdsp.dll from the folder of this module; null when it or one of its functions is missing.
const JdspApi* LoadJdsp();

}  // namespace tone
