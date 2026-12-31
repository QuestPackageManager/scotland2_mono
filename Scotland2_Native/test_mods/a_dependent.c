// Sorts before z_dependency by name but links to it, so directory order is the wrong load order.
#include "fixture.h"

extern int dependency_value(void);

static int value_at_load;

FIXTURE_EXPORT void setup(CModInfo* info) {
  info->id = "dependent";
  info->version = "2.0.0";
}
FIXTURE_EXPORT void load(void) { value_at_load = dependency_value(); }
FIXTURE_EXPORT int fixture_value(void) { return value_at_load; }
