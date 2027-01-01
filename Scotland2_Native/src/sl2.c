// Desktop implementation of the scotland2 C API (scotland2/modloader.h).
//
// All real work happens in the managed loader. This library exists because managed assemblies cannot portably export C
// functions, and cannot export variables such as modloader_jvm at all.

#include <stddef.h>
#include <stdlib.h>
#include <string.h>

#include "sl2_bind.h"

// The managed side mirrors these layouts by hand (Interop/CTypes.cs). A scotland2 release that changes them must not build.
_Static_assert(sizeof(void*) == 8, "only 64-bit targets are supported");
_Static_assert(sizeof(CModInfo) == 24, "CModInfo changed");
_Static_assert(offsetof(CModInfo, version_long) == 16, "CModInfo changed");
_Static_assert(sizeof(CModResult) == 40, "CModResult changed");
_Static_assert(offsetof(CModResult, path) == 24, "CModResult changed");
_Static_assert(offsetof(CModResult, handle) == 32, "CModResult changed");
_Static_assert(sizeof(CModResults) == 16, "CModResults changed");
_Static_assert(sizeof(CLoadFailed) == 16, "CLoadFailed changed");
_Static_assert(sizeof(CLoadResult) == 48, "CLoadResult changed");
_Static_assert(offsetof(CLoadResult, loaded) == 8, "CLoadResult changed");
_Static_assert(offsetof(CLoadResult, failed) == 8, "CLoadResult changed");
_Static_assert(sizeof(CLoadResults) == 16, "CLoadResults changed");
_Static_assert(sizeof(CMatchType) == 4 && sizeof(CLoadPhase) == 4 && sizeof(CLoadResultEnum) == 4, "enum size changed");
_Static_assert(MatchType_Strict == 0 && MatchType_ObjectName == 4, "CMatchType changed");
_Static_assert(LoadPhase_None == 0 && LoadPhase_Mods == 3, "CLoadPhase changed");
_Static_assert(LoadResult_NotFound == 0 && LoadResult_Failed == 1 && MatchType_Loaded == 2, "CLoadResultEnum changed");
_Static_assert(sizeof(CMonoHookResult) == 4, "enum size changed");
_Static_assert(sizeof(Sl2Api) == 176, "Sl2Api changed: bump SL2_API_VERSION and update Interop/Sl2Binding.cs");

MODLOADER_EXPORT modloader_jvm_type modloader_jvm = NULL;
MODLOADER_EXPORT void* modloader_libil2cpp_handle = NULL;
MODLOADER_EXPORT void* modloader_unity_handle = NULL;
MODLOADER_EXPORT bool libs_opened = false;
MODLOADER_EXPORT bool early_mods_opened = false;
MODLOADER_EXPORT bool late_mods_opened = false;
MODLOADER_EXPORT CLoadPhase current_load_phase = LoadPhase_None;

static Sl2Api g_api;

int32_t sl2_bind(Sl2Api const* api) {
  if (api == NULL) {
    memset(&g_api, 0, sizeof(g_api));
  } else {
    if (api->version != SL2_API_VERSION || api->size != sizeof(Sl2Api)) return 0;
    g_api = *api;
  }
  modloader_jvm = (modloader_jvm_type)g_api.jvm;
  modloader_libil2cpp_handle = g_api.libil2cpp_handle;
  modloader_unity_handle = g_api.unity_handle;
  return 1;
}

void sl2_set_state(int32_t phase, uint8_t libs, uint8_t early_mods, uint8_t late_mods) {
  current_load_phase = (CLoadPhase)phase;
  libs_opened = libs != 0;
  early_mods_opened = early_mods != 0;
  late_mods_opened = late_mods != 0;
}

static char const* or_empty(char const* value) { return value != NULL ? value : ""; }

char const* modloader_get_path(void) { return or_empty(g_api.path); }
char const* modloader_get_root_load_path(void) { return or_empty(g_api.root_load_path); }
char const* modloader_get_files_dir(void) { return or_empty(g_api.files_dir); }
char const* modloader_get_external_dir(void) { return or_empty(g_api.external_dir); }
char const* modloader_get_application_id(void) { return or_empty(g_api.application_id); }
char const* modloader_get_source_path(void) { return or_empty(g_api.source_path); }
char const* modloader_get_libil2cpp_path(void) { return or_empty(g_api.libil2cpp_path); }

// Unbound means the loader never started, which a mod should see as a failure.
bool modloader_get_failed(void) { return g_api.get_failed == NULL || g_api.get_failed() != 0; }

CModResult modloader_get_mod(CModInfo* info, CMatchType match_type) {
  CModResult result = { 0 };
  if (g_api.get_mod != NULL && info != NULL) g_api.get_mod(info, (int32_t)match_type, &result);
  return result;
}

bool modloader_force_unload(CModInfo info, CMatchType match_type) {
  return g_api.force_unload != NULL && g_api.force_unload(&info, (int32_t)match_type) != 0;
}

CModResults modloader_get_loaded(void) {
  CModResults results = { 0 };
  if (g_api.get_loaded != NULL) g_api.get_loaded(&results);
  return results;
}

CLoadResults modloader_get_all(void) {
  CLoadResults results = { 0 };
  if (g_api.get_all != NULL) g_api.get_all(&results);
  return results;
}

void modloader_free_results(CModResults* results) {
  if (g_api.free_results != NULL && results != NULL) g_api.free_results(results);
}

CLoadResultEnum modloader_require_mod(CModInfo* info, CMatchType match_type) {
  if (g_api.require_mod == NULL || info == NULL) return LoadResult_NotFound;
  return (CLoadResultEnum)g_api.require_mod(info, (int32_t)match_type);
}

bool modloader_add_ld_library_path(char const* path) {
  return g_api.add_library_path != NULL && path != NULL && g_api.add_library_path(path) != 0;
}

CMonoHookResult modloader_mono_hook_install(void* method, void* hook, int32_t* id, char const** error) {
  if (g_api.mono_hook_install == NULL || method == NULL || hook == NULL || id == NULL) {
    if (error != NULL) *error = g_api.mono_hook_install == NULL ? "the modloader is not running" : "an argument is NULL";
    return g_api.mono_hook_install == NULL ? MonoHook_Unavailable : MonoHook_Failed;
  }
  return (CMonoHookResult)g_api.mono_hook_install(method, hook, id, error);
}

bool modloader_mono_hook_uninstall(int32_t id) {
  return g_api.mono_hook_uninstall != NULL && g_api.mono_hook_uninstall(id) != 0;
}

void* modloader_mono_hook_call_original(int32_t id, void* const* args, void* result) {
  // Nothing can be returned here that the caller would not mistake for a result. No hook can exist either.
  if (g_api.mono_hook_call_original == NULL) abort();
  return g_api.mono_hook_call_original(id, args, result);
}
