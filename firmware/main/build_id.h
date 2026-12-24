/* What this firmware calls itself in HELLO and on its console (docs/PROTOCOL.md 3, 11): OWLOS's version,
 * then, after a plus, the build the OWLOS server made it as (docs/ARCHITECTURE.md 11.4) - the built_id.h the
 * server writes beside the screens it builds in. A firmware built by hand has none: "0.1.0". */
#pragma once

#include "owl_version.h"

#if defined(__has_include)
#if __has_include("built_id.h")
#include "built_id.h"
#endif
#endif

#ifdef OWL_BUILD_ID
#define OWL_FIRMWARE OWLOS_VERSION "+" OWL_BUILD_ID
#else
#define OWL_FIRMWARE OWLOS_VERSION
#endif
