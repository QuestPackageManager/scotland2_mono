//! Hooks C# methods of games that use Mono, through the MonoMod that BepInEx or BSIPA already loaded.
//!
//! Uses the `modloader_mono_hook_*` functions in [`scotland2_raw`](crate::scotland2_raw). A mod that does cannot load with an
//! sl2 older than them.
//!
//! ```no_run
//! use scotland2_rs::mono_hook::MonoHook;
//! use std::ffi::c_void;
//!
//! static ADD: MonoHook = MonoHook::new();
//!
//! extern "C" fn add(mut a: i32, mut b: i32) -> i32 {
//!     let mut args = [(&raw mut a).cast(), (&raw mut b).cast()];
//!     // SAFETY: the method takes and returns these
//!     match unsafe { ADD.call_original::<i32>(&mut args) } {
//!         Ok(sum) => sum + 1000,
//!         Err(_exception) => 0,
//!     }
//! }
//!
//! # fn method_object() -> *mut c_void { unimplemented!() }
//! let method: *mut c_void = method_object(); // from mono_method_get_object
//! // SAFETY: `add` has the signature of the method
//! unsafe { ADD.install(method, add as *const c_void) }.unwrap();
//! ```

#![allow(non_upper_case_globals)] // The results, which are named as bindgen does.

use crate::scotland2_raw::*;
use std::{
    error::Error,
    ffi::{c_void, CStr},
    fmt,
    mem::MaybeUninit,
    ptr::null,
    sync::{
        atomic::{AtomicBool, AtomicI32, Ordering},
        Mutex, PoisonError,
    },
};

/// Why a hook could not be installed.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum InstallError {
    /// This [`MonoHook`] is already installed.
    AlreadyInstalled,
    /// The game does not use Mono, or MonoMod is missing or has an unknown version.
    Unavailable(String),
    /// MonoMod cannot hook this method, or its parameters cannot be passed to native code.
    Unsupported(String),
    Failed(String),
}

impl fmt::Display for InstallError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::AlreadyInstalled => f.write_str("the hook is already installed"),
            Self::Unavailable(e) | Self::Unsupported(e) | Self::Failed(e) => f.write_str(e),
        }
    }
}

impl Error for InstallError {}

/// A hook of a C# method. Meant to be a `static`, for the function that replaces the method to call the original.
///
/// A method can have any number of hooks, also from Harmony. The last one installed runs first.
#[derive(Debug)]
pub struct MonoHook {
    /// Negative before it was first installed.
    id: AtomicI32,
    installed: AtomicBool,
    lock: Mutex<()>,
}

impl MonoHook {
    pub const fn new() -> Self {
        Self {
            id: AtomicI32::new(-1),
            installed: AtomicBool::new(false),
            lock: Mutex::new(()),
        }
    }

    /// Makes calls to the method go to `hook`.
    ///
    /// # Safety
    /// `method` must be a `MonoReflectionMethod*`, from `mono_method_get_object`. `hook` must be an `extern "C"` function that
    /// takes `this` first if the method is not static, then the parameters, all as Mono stores them: references as pointers,
    /// structs by value, `bool` as one byte, and `char` as `u16`. It must not unwind. To throw a C# exception, it can end
    /// with `mono_raise_exception`, which drops nothing that is still alive.
    pub unsafe fn install(&self, method: *mut c_void, hook: *const c_void) -> Result<(), InstallError> {
        let _guard = self.lock.lock().unwrap_or_else(PoisonError::into_inner);
        if self.is_installed() {
            return Err(InstallError::AlreadyInstalled);
        }

        let mut error = null();
        // The hook can run before this returns, and needs the id then.
        // SAFETY: up to the caller
        let result = unsafe { modloader_mono_hook_install(method, hook.cast_mut(), self.id.as_ptr(), &mut error) };
        if result == CMonoHookResult_MonoHook_Installed {
            self.installed.store(true, Ordering::Release);
            return Ok(());
        }
        let message = if error.is_null() {
            String::new()
        } else {
            // SAFETY: the message is never freed
            unsafe { CStr::from_ptr(error) }.to_string_lossy().into_owned()
        };
        Err(match result {
            CMonoHookResult_MonoHook_Unavailable => InstallError::Unavailable(message),
            CMonoHookResult_MonoHook_Unsupported => InstallError::Unsupported(message),
            _ => InstallError::Failed(message),
        })
    }

    /// Returns false if the hook is not installed. Mods that can be unloaded must do this in `unload`.
    pub fn uninstall(&self) -> bool {
        let _guard = self.lock.lock().unwrap_or_else(PoisonError::into_inner);
        if !self.is_installed() {
            return false;
        }
        // SAFETY: the id is from sl2
        let uninstalled = unsafe { modloader_mono_hook_uninstall(self.id.load(Ordering::Acquire)) };
        if uninstalled {
            self.installed.store(false, Ordering::Release);
        }
        uninstalled
    }

    pub fn is_installed(&self) -> bool {
        self.installed.load(Ordering::Acquire)
    }

    /// Calls the method without this hook, but with others that were installed before it. Also works after uninstalling it.
    ///
    /// Returns the `MonoException*` if the method throws one. The garbage collector only knows about it while it is on the
    /// stack.
    ///
    /// # Safety
    /// `args` must have a pointer to each argument, starting with `this`. Those and `R` must be what [`install`](Self::install)
    /// describes, and `R` is `()` for `void`.
    ///
    /// # Panics
    /// Panics if the hook was never installed.
    pub unsafe fn call_original<R>(&self, args: &mut [*mut c_void]) -> Result<R, *mut c_void> {
        let id = self.id.load(Ordering::Acquire);
        assert!(id >= 0, "the hook was never installed");
        let mut result = MaybeUninit::<R>::uninit();
        // SAFETY: up to the caller. The result is written unless there is an exception, or none for `()`
        unsafe {
            let exception = modloader_mono_hook_call_original(id, args.as_ptr(), result.as_mut_ptr().cast());
            if exception.is_null() {
                Ok(result.assume_init())
            } else {
                Err(exception)
            }
        }
    }
}

impl Default for MonoHook {
    fn default() -> Self {
        Self::new()
    }
}
