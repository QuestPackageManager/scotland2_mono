// Hostile setup: clears both strings.
#include "fixture.h"

FIXTURE_EXPORT void setup(CModInfo* info) {
  info->id = NULL;
  info->version = NULL;
}
