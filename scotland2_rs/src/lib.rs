//! Upstream scotland2_rs, and what only sl2 for desktop games has: the `modloader_mono_hook_*` functions in
//! [`scotland2_raw`], and [`mono_hook`] which is easier to use. build.rs adds what it needs to link to that sl2.

pub mod mono_hook;
pub mod scotland2_raw;

pub use upstream::*;
