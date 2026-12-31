#include "fixture.h"

static int value = 1;

FIXTURE_EXPORT void setup(CModInfo* info) {
  info->id = "dependency";
  info->version = "1.0.0";
}
FIXTURE_EXPORT void load(void) { value = 99; }
FIXTURE_EXPORT int dependency_value(void) { return value; }
