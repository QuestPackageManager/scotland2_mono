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
//! extern "C" fn add(a: i32, b: i32) -> i32 {
//!     // SAFETY: this is the signature of the method
//!     match unsafe { ADD.call_original(|original: extern "C" fn(i32, i32) -> i32| original(a, b)) } {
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
    mem::transmute_copy,
    ptr::{null, null_mut},
    sync::{
        atomic::{AtomicBool, AtomicI32, AtomicPtr, Ordering},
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
    id: AtomicI32,
    /// Null before it was first installed.
    original: AtomicPtr<c_void>,
    installed: AtomicBool,
    lock: Mutex<()>,
}

impl MonoHook {
    pub const fn new() -> Self {
        Self {
            id: AtomicI32::new(0),
            original: AtomicPtr::new(null_mut()),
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
        // The hook can run before this returns, and needs the original then.
        // SAFETY: up to the caller
        let result = unsafe {
            modloader_mono_hook_install(method, hook.cast_mut(), self.id.as_ptr(), self.original.as_ptr(), &mut error)
        };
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

    /// A function with the signature of the hook that calls the method without it, but with others that were installed before
    /// it. Also works after uninstalling the hook. `None` if it was never installed.
    ///
    /// C# exceptions cannot go through native code, so use [`take_exception`] after each call, or
    /// [`call_original`](Self::call_original) instead.
    pub fn original(&self) -> Option<*const c_void> {
        let original = self.original.load(Ordering::Acquire).cast_const();
        (!original.is_null()).then_some(original)
    }

    /// Gives [`original`](Self::original) to `call`, which has to call it as its last call of C#. `F` is the type of the
    /// function.
    ///
    /// Returns the `MonoException*` if the method throws one. The garbage collector only knows about it while it is on the
    /// stack.
    ///
    /// # Safety
    /// `F` must be an `extern "C" fn` with the signature that [`install`](Self::install) describes. If the method throws, it
    /// returns zeros, so they must be valid for its result: use `Option` or pointers for references.
    ///
    /// # Panics
    /// Panics if the hook was never installed.
    pub unsafe fn call_original<F: Copy, R>(&self, call: impl FnOnce(F) -> R) -> Result<R, *mut c_void> {
        const { assert!(size_of::<F>() == size_of::<*const c_void>()) };
        let original = self.original().expect("the hook was never installed");
        // SAFETY: up to the caller
        let result = call(unsafe { transmute_copy::<*const c_void, F>(&original) });
        // SAFETY: the thread has just called C#
        match unsafe { take_exception() } {
            Some(exception) => Err(exception),
            None => Ok(result),
        }
    }
}

/// Returns the `MonoException*` that the last original called on this thread threw, and forgets it.
///
/// # Safety
/// The thread must be attached to Mono. The garbage collector only knows about the exception while it is on the stack.
pub unsafe fn take_exception() -> Option<*mut c_void> {
    // SAFETY: up to the caller
    let exception = unsafe { modloader_mono_hook_take_exception() };
    (!exception.is_null()).then_some(exception)
}

impl Default for MonoHook {
    fn default() -> Self {
        Self::new()
    }
}
