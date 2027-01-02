#pragma once
// Hooks C# methods of games that use Mono, through the MonoMod that BepInEx or BSIPA already loaded.
//
// Only sl2 for desktop games has this, and only since SL2_API_VERSION 2. A mod that should also load with an older sl2 has to
// look the functions up at runtime. The Rust bindings in scotland2_rs/ do.

#include <stdbool.h>
#include <stdint.h>

#include "scotland2/_config.h"

typedef enum {
  MonoHook_Installed = 0,
  // The game does not use Mono, or MonoMod is missing or has an unknown version.
  MonoHook_Unavailable = 1,
  // MonoMod cannot hook this method, or its parameters cannot be passed to native code.
  MonoHook_Unsupported = 2,
  MonoHook_Failed = 3,
} CMonoHookResult;

// Makes calls to a C# method go to a native function instead. A method can have any number of hooks, also from Harmony. The
// last one installed runs first.
//
// method    MonoReflectionMethod*, from mono_method_get_object. Must not be abstract, or have type arguments that are
//           reference types.
// hook      Takes `this` first if the method is not static, then the parameters, all as Mono stores them: references as
//           pointers, structs by value, bool as one byte, char as uint16_t. Nothing may unwind out of it. To throw a C#
//           exception, end it with mono_raise_exception.
// id        Is set to what modloader_mono_hook_uninstall needs.
// original  Is set to a function with the signature of the hook. It calls the method without this hook, but with others that
//           were installed before it. Also works after uninstalling it, and is never freed.
//           Call modloader_mono_hook_take_exception after each call, as C# exceptions cannot go through native code.
// error     Is set to a message if this fails. May be NULL. The message is never freed.
//
// id and original are set before the hook can first run, and are only valid if this succeeds.
MODLOADER_FUNC CMonoHookResult modloader_mono_hook_install(void* method, void* hook, int32_t* id, void** original,
                                                           char const** error);

// Returns false if the hook is not installed. Mods that can be unloaded must do this in `unload`.
MODLOADER_FUNC bool modloader_mono_hook_uninstall(int32_t id);

// Returns the MonoException* that the last original called on this thread threw, and forgets it. In that case, the original
// returned zeros. Returns NULL if it threw none.
//
// The garbage collector only knows about the exception while it is on the stack.
MODLOADER_FUNC void* modloader_mono_hook_take_exception(void);
