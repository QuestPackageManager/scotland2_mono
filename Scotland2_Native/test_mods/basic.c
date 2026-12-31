// A normal mod. The id and version are string literals, as in real mods: the loader must not free them.
#include "fixture.h"

static int calls[4];

FIXTURE_EXPORT void setup(CModInfo* info) {
  calls[0]++;
  info->id = "basic-mod";
  info->version = "1.2.3";
  info->version_long = 42;
}
FIXTURE_EXPORT void load(void) { calls[1]++; }
FIXTURE_EXPORT void late_load(void) { calls[2]++; }
FIXTURE_EXPORT void unload(void) { calls[3]++; }

FIXTURE_EXPORT int fixture_calls(int entry) { return calls[entry]; }
