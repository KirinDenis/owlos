// The firmware's version: what HELLO says, the console's READY and the
// flasher's manifest. One place; the firmware's CMakeLists.txt reads it from
// here too. A firmware the OWLOS server built says its build after it, with a
// plus: "0.1.0+3fa2c1d09e8b" (main/build_id.h).
#pragma once

#define OWLOS_VERSION "0.1.0"
