//! The C API of sl2: upstream's bindings for `modloader.h`, and those for `mono_hook.h`, which only sl2 for desktop games has.
//!
//! The `modloader_mono_hook_*` functions here look the exported ones up in the sl2 that is already loaded. Linking to them
//! would keep a mod from loading with an older sl2. [`MonoHook`](crate::mono_hook::MonoHook) is easier to use.

#![allow(non_upper_case_globals)]

use crate::mono_hook::Functions;
use std::ffi::{c_char, c_int, c_void};

pub use upstream::scotland2_raw::*;

/// What [`modloader_mono_hook_install`] returns.
pub type CMonoHookResult = c_int;
pub const CMonoHookResult_MonoHook_Installed: CMonoHookResult = 0;
/// The game does not use Mono, or MonoMod or sl2 is missing or has a version without what this needs.
pub const CMonoHookResult_MonoHook_Unavailable: CMonoHookResult = 1;
/// MonoMod cannot hook this method, or its parameters cannot be passed to native code.
pub const CMonoHookResult_MonoHook_Unsupported: CMonoHookResult = 2;
pub const CMonoHookResult_MonoHook_Failed: CMonoHookResult = 3;

/// Makes calls to a C# method go to a native function instead.
///
/// Writes the id of the hook to `id` before it can first run. If this fails, sets `error` to a message that is never freed.
///
/// # Safety
/// `method` must be a `MonoReflectionMethod*`, and `hook` what [`MonoHook::install`](crate::mono_hook::MonoHook::install)
/// describes. `id` must be valid, and `error` valid or null.
pub unsafe fn modloader_mono_hook_install(
    method: *mut c_void,
    hook: *mut c_void,
    id: *mut i32,
    error: *mut *const c_char,
) -> CMonoHookResult {
    // SAFETY: up to the caller
    unsafe {
        if let Some(functions) = Functions::get() {
            return (functions.install)(method, hook, id, error);
        }
        if !error.is_null() {
            *error = c"sl2 is not loaded, or too old to hook C# methods".as_ptr();
        }
    }
    CMonoHookResult_MonoHook_Unavailable
}

/// Returns false if the hook is not installed. Mods that can be unloaded must do this in `unload`.
///
/// # Safety
/// `id` must be from [`modloader_mono_hook_install`].
pub unsafe fn modloader_mono_hook_uninstall(id: i32) -> bool {
    // SAFETY: up to the caller
    Functions::get().is_some_and(|functions| unsafe { (functions.uninstall)(id) })
}

/// Calls the method without this hook. Returns null, or the `MonoException*` that it threw, in which case there is no result.
///
/// # Safety
/// `id` must be from [`modloader_mono_hook_install`]. `args` must point to a pointer to each argument, starting with `this`.
/// `result` must have room for what the method returns, and is not used for `void`.
///
/// # Panics
/// Panics if sl2 has no such function, in which case no hook can exist either.
pub unsafe fn modloader_mono_hook_call_original(
    id: i32,
    args: *const *mut c_void,
    result: *mut c_void,
) -> *mut c_void {
    let functions = Functions::get().expect("sl2 cannot hook C# methods");
    // SAFETY: up to the caller
    unsafe { (functions.call_original)(id, args, result) }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::{
        ffi::CStr,
        ptr::{null, null_mut},
    };

    #[test]
    fn without_sl2_hooks_are_unavailable() {
        let (mut id, mut error) = (-1, null());
        // SAFETY: nothing uses the other pointers without sl2
        unsafe {
            let result = modloader_mono_hook_install(null_mut(), null_mut(), &mut id, &mut error);
            assert_eq!(result, CMonoHookResult_MonoHook_Unavailable);
            assert!(CStr::from_ptr(error).to_str().unwrap().contains("sl2"));
            assert!(!modloader_mono_hook_uninstall(id));
        }
    }
}
