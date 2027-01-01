//! Hooks C# methods of games that use Mono, through the MonoMod that BepInEx or BSIPA already loaded.
//!
//! Bindings for `mono_hook.h`. They find the sl2 that is already loaded instead of linking to it, so a mod with them also
//! loads with an sl2 that is too old, and installing a hook returns [`InstallError::Unavailable`].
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

use std::{
    error::Error,
    ffi::{c_char, c_void, CStr},
    fmt, mem,
    mem::MaybeUninit,
    ptr::null,
    sync::{
        atomic::{AtomicBool, AtomicI32, Ordering},
        Mutex, OnceLock, PoisonError,
    },
};

/// The functions that sl2 exports, as `mono_hook.h` describes them. [`MonoHook`] is easier to use.
#[derive(Debug, Clone, Copy)]
pub struct Functions {
    /// Returns 0, or why it failed: 1 for unavailable, 2 for unsupported, and others.
    pub install: unsafe extern "C" fn(
        method: *mut c_void,
        hook: *mut c_void,
        id: *mut i32,
        error: *mut *const c_char,
    ) -> i32,
    pub uninstall: unsafe extern "C" fn(id: i32) -> bool,
    /// Returns the exception that the original threw, or null.
    pub call_original: unsafe extern "C" fn(
        id: i32,
        args: *const *mut c_void,
        result: *mut c_void,
    ) -> *mut c_void,
}

impl Functions {
    /// Returns `None` if sl2 is not loaded, or too old to have them.
    pub fn get() -> Option<&'static Self> {
        static FUNCTIONS: OnceLock<Functions> = OnceLock::new();
        if let Some(functions) = FUNCTIONS.get() {
            return Some(functions);
        }

        let library = sl2::find()?;
        let symbol = |name: &CStr| {
            let address = library.symbol(name);
            (!address.is_null()).then_some(address)
        };
        // SAFETY: these are their signatures in mono_hook.h
        let functions = unsafe {
            Self {
                install: mem::transmute::<
                    *mut c_void,
                    unsafe extern "C" fn(*mut c_void, *mut c_void, *mut i32, *mut *const c_char) -> i32,
                >(symbol(c"modloader_mono_hook_install")?),
                uninstall: mem::transmute::<*mut c_void, unsafe extern "C" fn(i32) -> bool>(symbol(
                    c"modloader_mono_hook_uninstall",
                )?),
                call_original: mem::transmute::<
                    *mut c_void,
                    unsafe extern "C" fn(i32, *const *mut c_void, *mut c_void) -> *mut c_void,
                >(symbol(c"modloader_mono_hook_call_original")?),
            }
        };
        Some(FUNCTIONS.get_or_init(|| functions))
    }
}

/// Why a hook could not be installed.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum InstallError {
    /// This [`MonoHook`] is already installed.
    AlreadyInstalled,
    /// The game does not use Mono, or MonoMod or sl2 is missing or has a version without what this needs.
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
        let functions = Functions::get().ok_or_else(|| {
            InstallError::Unavailable("sl2 is not loaded, or too old to hook C# methods".into())
        })?;
        let _guard = self.lock.lock().unwrap_or_else(PoisonError::into_inner);
        if self.is_installed() {
            return Err(InstallError::AlreadyInstalled);
        }

        let mut error = null();
        // The hook can run before this returns, and needs the id then.
        // SAFETY: up to the caller
        let result = unsafe { (functions.install)(method, hook.cast_mut(), self.id.as_ptr(), &mut error) };
        if result == 0 {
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
            1 => InstallError::Unavailable(message),
            2 => InstallError::Unsupported(message),
            _ => InstallError::Failed(message),
        })
    }

    /// Returns false if the hook is not installed. Mods that can be unloaded must do this in `unload`.
    pub fn uninstall(&self) -> bool {
        let _guard = self.lock.lock().unwrap_or_else(PoisonError::into_inner);
        let Some(functions) = Functions::get().filter(|_| self.is_installed()) else {
            return false;
        };
        // SAFETY: the id is from sl2
        let uninstalled = unsafe { (functions.uninstall)(self.id.load(Ordering::Acquire)) };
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
        let functions = Functions::get().filter(|_| id >= 0).expect("the hook was never installed");
        let mut result = MaybeUninit::<R>::uninit();
        // SAFETY: up to the caller. The result is written unless there is an exception, or none for `()`
        unsafe {
            let exception = (functions.call_original)(id, args.as_ptr(), result.as_mut_ptr().cast());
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

/// Finds the sl2 that is already loaded, and never loads one.
#[cfg(unix)]
mod sl2 {
    use std::ffi::{c_void, CStr};

    /// From `dlopen`, never closed.
    pub(super) struct Library(*mut c_void);

    impl Library {
        pub(super) fn symbol(&self, name: &CStr) -> *mut c_void {
            // SAFETY: the handle is valid
            unsafe { libc::dlsym(self.0, name.as_ptr()) }
        }
    }

    fn open(path: &CStr) -> Option<Library> {
        // SAFETY: nothing is loaded, so no code runs
        let handle = unsafe { libc::dlopen(path.as_ptr(), libc::RTLD_LAZY | libc::RTLD_NOLOAD) };
        (!handle.is_null()).then_some(Library(handle))
    }

    #[cfg(not(target_os = "macos"))]
    pub(super) fn find() -> Option<Library> {
        open(c"libsl2.so")
    }

    /// Goes through the loaded libraries, because macOS only looks them up by their path.
    #[cfg(target_os = "macos")]
    pub(super) fn find() -> Option<Library> {
        extern "C" {
            fn _dyld_image_count() -> u32;
            fn _dyld_get_image_name(index: u32) -> *const libc::c_char;
        }

        // SAFETY: the name is null if the image was unloaded in the meantime
        unsafe {
            (0.._dyld_image_count())
                .map(|index| _dyld_get_image_name(index))
                .filter(|name| !name.is_null())
                .map(|name| CStr::from_ptr(name))
                .find(|path| path.to_bytes().ends_with(b"/libsl2.dylib"))
                .and_then(open)
        }
    }
}

/// Finds the sl2 that is already loaded, and never loads one.
#[cfg(windows)]
mod sl2 {
    use std::ffi::{c_char, c_void, CStr};

    #[link(name = "kernel32")]
    extern "system" {
        fn GetModuleHandleA(name: *const c_char) -> *mut c_void;
        fn GetProcAddress(module: *mut c_void, name: *const c_char) -> *mut c_void;
    }

    pub(super) struct Library(*mut c_void);

    impl Library {
        pub(super) fn symbol(&self, name: &CStr) -> *mut c_void {
            // SAFETY: the handle is valid
            unsafe { GetProcAddress(self.0, name.as_ptr()) }
        }
    }

    pub(super) fn find() -> Option<Library> {
        // SAFETY: the name is NUL terminated
        let module = unsafe { GetModuleHandleA(c"sl2.dll".as_ptr()) };
        (!module.is_null()).then_some(Library(module))
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ptr::null_mut;

    #[test]
    fn without_sl2_hooks_are_unavailable() {
        let hook = MonoHook::new();
        // SAFETY: nothing uses the pointers without sl2
        let result = unsafe { hook.install(null_mut(), null()) };
        assert!(matches!(result, Err(InstallError::Unavailable(_))));
        assert!(!hook.is_installed() && !hook.uninstall());
    }
}
