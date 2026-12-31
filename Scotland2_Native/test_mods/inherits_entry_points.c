// Has no entry points but links to a mod that does. dlsym() on Unix also searches dependencies, so a naive loader would
// find and re-run the entry points of basic.
#include "fixture.h"

extern int fixture_calls(int entry);

FIXTURE_EXPORT int fixture_dependency_setups(void) { return fixture_calls(0); }
