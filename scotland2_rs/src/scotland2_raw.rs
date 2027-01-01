//! The C API of sl2: upstream's bindings for `modloader.h`, and those for `mono_hook.h`, which only sl2 for desktop games has.
//!
//! [`MonoHook`](crate::mono_hook::MonoHook) is an easier way to use the latter.

#![allow(non_upper_case_globals)]

use std::ffi::{c_char, c_int, c_void};

pub use upstream::scotland2_raw::*;

/// What [`modloader_mono_hook_install`] returns.
pub type CMonoHookResult = c_int;
pub const CMonoHookResult_MonoHook_Installed: CMonoHookResult = 0;
/// The game does not use Mono, or MonoMod is missing or has an unknown version.
pub const CMonoHookResult_MonoHook_Unavailable: CMonoHookResult = 1;
/// MonoMod cannot hook this method, or its parameters cannot be passed to native code.
pub const CMonoHookResult_MonoHook_Unsupported: CMonoHookResult = 2;
pub const CMonoHookResult_MonoHook_Failed: CMonoHookResult = 3;

extern "C" {
    /// Makes calls to a C# method go to a native function instead.
    ///
    /// Writes the id of the hook to `id` before it can first run. If this fails, sets `error` to a message that is never
    /// freed.
    ///
    /// # Safety
    /// `method` must be a `MonoReflectionMethod*`, and `hook` what
    /// [`MonoHook::install`](crate::mono_hook::MonoHook::install) describes. `id` must be valid, and `error` valid or null.
    pub fn modloader_mono_hook_install(
        method: *mut c_void,
        hook: *mut c_void,
        id: *mut i32,
        error: *mut *const c_char,
    ) -> CMonoHookResult;

    /// Returns false if the hook is not installed. Mods that can be unloaded must do this in `unload`.
    ///
    /// # Safety
    /// `id` must be from [`modloader_mono_hook_install`].
    pub fn modloader_mono_hook_uninstall(id: i32) -> bool;

    /// Calls the method without this hook. Returns null, or the `MonoException*` that it threw, in which case there is no
    /// result.
    ///
    /// # Safety
    /// `id` must be from [`modloader_mono_hook_install`]. `args` must point to a pointer to each argument, starting with
    /// `this`. `result` must have room for what the method returns, and is not used for `void`.
    pub fn modloader_mono_hook_call_original(
        id: i32,
        args: *const *mut c_void,
        result: *mut c_void,
    ) -> *mut c_void;
}
