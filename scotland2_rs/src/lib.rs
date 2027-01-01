//! Upstream scotland2_rs, and what only sl2 for desktop games has: the `modloader_mono_hook_*` functions in
//! [`scotland2_raw`], and [`mono_hook`] which is easier to use. build.rs adds what it needs to link on Windows.

pub mod mono_hook;
/// Shadows upstream's module of the same name, and has everything from it.
pub mod scotland2_raw;

pub use upstream::*;
