//! Upstream already links to `sl2`, but only has the library for Android. This adds the import library for `sl2.dll`.
//!
//! TODO: Figure out how scotland2_rs should handle bindings for multiple targets. Upstream generates them from the Android
//! package, and links to its libsl2.so on every target. Linux and macOS need their own library too. Once upstream can do
//! that, this crate is not needed.

use implib::{Flavor, ImportLibrary, MachineType};
use std::{env, fs, fs::File, path::PathBuf};

fn main() {
    let def = PathBuf::from(env::var_os("CARGO_MANIFEST_DIR").unwrap()).join("../Scotland2_Native/src/sl2.def");
    println!("cargo:rerun-if-changed={}", def.display());

    if env::var("CARGO_CFG_TARGET_OS").unwrap() != "windows" || env::var_os("CARGO_FEATURE_LINK").is_none() {
        return;
    }

    let (flavor, name) = match env::var("CARGO_CFG_TARGET_ENV").unwrap().as_str() {
        "msvc" => (Flavor::Msvc, "sl2.lib"),
        _ => (Flavor::Gnu, "libsl2.dll.a"),
    };
    let out = PathBuf::from(env::var_os("OUT_DIR").unwrap());
    let def = fs::read_to_string(def).unwrap();
    ImportLibrary::new(&def, MachineType::AMD64, flavor)
        .unwrap()
        .write_to(&mut File::create(out.join(name)).unwrap())
        .unwrap();
    println!("cargo:rustc-link-search=native={}", out.display());
}
