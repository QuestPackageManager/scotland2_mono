// Calls the modloader C API the way a mod does: by linking to sl2.
#include <string.h>

#include "fixture.h"

static int phase_in_setup = -1;

FIXTURE_EXPORT void setup(CModInfo* info) {
  phase_in_setup = (int)current_load_phase;
  info->id = "api-user";
  info->version = "3.1.4";
}

FIXTURE_EXPORT int fixture_phase_in_setup(void) { return phase_in_setup; }
FIXTURE_EXPORT int fixture_libs_opened(void) { return libs_opened; }
FIXTURE_EXPORT int fixture_late_mods_opened(void) { return late_mods_opened; }
FIXTURE_EXPORT void* fixture_unity_handle(void) { return modloader_unity_handle; }
FIXTURE_EXPORT int fixture_get_failed(void) { return modloader_get_failed(); }
FIXTURE_EXPORT char const* fixture_files_dir(void) { return modloader_get_files_dir(); }
FIXTURE_EXPORT int fixture_files_dir_is_stable(void) { return modloader_get_files_dir() == modloader_get_files_dir(); }

// Returns version_long of the mod, or -1 if it is not found or the strings are wrong.
FIXTURE_EXPORT int fixture_find(char const* id) {
  CModInfo query = { id, NULL, 0 };
  CModResult result = modloader_get_mod(&query, MatchType_IdOnly);
  if (result.handle == NULL) return -1;
  if (strcmp(result.info.id, id) != 0 || result.info.version == NULL || result.path == NULL) return -1;
  return (int)result.info.version_long;
}

// Returns the number of loaded objects, or -1 if any entry is malformed.
FIXTURE_EXPORT int fixture_count_loaded(void) {
  CModResults results = modloader_get_loaded();
  int count = (int)results.size;
  for (size_t i = 0; i < results.size; i++) {
    CModResult const* mod = &results.array[i];
    if (mod->info.id == NULL || mod->info.version == NULL || mod->path == NULL || mod->handle == NULL) count = -1;
  }
  modloader_free_results(&results);
  return count;
}

// Returns the number of failed objects, or -1 if a failure has no message.
FIXTURE_EXPORT int fixture_count_failed(void) {
  CLoadResults results = modloader_get_all();
  int failed = 0;
  for (size_t i = 0; i < results.size; i++) {
    if (results.array[i].result != LoadResult_Failed) continue;
    if (results.array[i].failed.failure == NULL || results.array[i].failed.failure[0] == '\0') return -1;
    failed++;
  }
  return failed;
}

FIXTURE_EXPORT int fixture_require(char const* id) {
  CModInfo query = { id, NULL, 0 };
  return (int)modloader_require_mod(&query, MatchType_IdOnly);
}

FIXTURE_EXPORT int fixture_unload(char const* id) {
  CModInfo query = { id, NULL, 0 };
  return modloader_force_unload(query, MatchType_IdOnly);
}
