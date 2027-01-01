#pragma once
// Private interface between sl2 and the managed loader (Scotland2.Mono/Interop/Sl2Binding.cs).
// Mods must not use it: they use scotland2/modloader.h.
//
// Bump SL2_API_VERSION on any layout change here. sl2_bind refuses a table with another version or size, so a mismatched
// pair fails loudly instead of calling through garbage pointers.

#include <stdbool.h>
#include <stdint.h>

#include "mono_hook.h"
#include "scotland2/modloader.h"

#define SL2_API_VERSION 2u

#ifdef __cplusplus
extern "C" {
#endif

typedef struct {
  uint32_t version;
  uint32_t size;

  // UTF-8, owned by the managed side, valid until the process exits.
  char const* path;
  char const* root_load_path;
  char const* files_dir;
  char const* external_dir;
  char const* application_id;
  char const* source_path;
  char const* libil2cpp_path;

  void* jvm;
  void* libil2cpp_handle;
  void* unity_handle;

  // Results go through out pointers so no struct is returned by value across the managed boundary.
  uint8_t (*get_failed)(void);
  void (*get_mod)(CModInfo const* info, int32_t match_type, CModResult* out);
  uint8_t (*force_unload)(CModInfo const* info, int32_t match_type);
  void (*get_loaded)(CModResults* out);
  void (*get_all)(CLoadResults* out);
  void (*free_results)(CModResults* results);
  int32_t (*require_mod)(CModInfo const* info, int32_t match_type);
  uint8_t (*add_library_path)(char const* path);

  int32_t (*mono_hook_install)(void* method, void* hook, int32_t* id, char const** error);
  uint8_t (*mono_hook_uninstall)(int32_t id);
  void* (*mono_hook_call_original)(int32_t id, void* const* args, void* result);
} Sl2Api;

// Copies the table. Returns 1 on success, 0 when the version or size does not match. NULL unbinds.
MODLOADER_FUNC int32_t sl2_bind(Sl2Api const* api);

// Publishes the exported state variables.
MODLOADER_FUNC void sl2_set_state(int32_t phase, uint8_t libs, uint8_t early_mods, uint8_t late_mods);

#ifdef __cplusplus
}
#endif
