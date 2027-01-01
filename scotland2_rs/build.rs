//! Upstream already links to `sl2`, but only has the library for Android. This makes one to link to for desktop games, from
//! the names in sl2.def. Mods only need it to be built: in a game, they get the sl2 that the modloader loaded.
//!
//! TODO: Figure out how scotland2_rs should handle bindings for multiple targets. Upstream generates them from the Android
//! package, and links to its libsl2.so on every target. Once upstream can do that, this is not needed.

use implib::{Flavor, ImportLibrary, MachineType};
use std::{
    env, fs,
    fs::File,
    path::{Path, PathBuf},
};

fn main() {
    let def = PathBuf::from(env::var_os("CARGO_MANIFEST_DIR").unwrap()).join("../Scotland2_Native/src/sl2.def");
    println!("cargo:rerun-if-changed={}", def.display());
    if env::var_os("CARGO_FEATURE_LINK").is_none() {
        return;
    }

    let def = fs::read_to_string(def).unwrap();
    let out = PathBuf::from(env::var_os("OUT_DIR").unwrap());
    match env::var("CARGO_CFG_TARGET_OS").unwrap().as_str() {
        "windows" => import_library(&def, &out),
        "linux" => stub_library(&def, &out),
        "macos" => text_stub(&def, &out),
        _ => return,
    }
    println!("cargo:rustc-link-search=native={}", out.display());
}

fn import_library(def: &str, out: &Path) {
    let (flavor, name) = match env::var("CARGO_CFG_TARGET_ENV").unwrap().as_str() {
        "msvc" => (Flavor::Msvc, "sl2.lib"),
        _ => (Flavor::Gnu, "libsl2.dll.a"),
    };
    ImportLibrary::new(def, MachineType::AMD64, flavor)
        .unwrap()
        .write_to(&mut File::create(out.join(name)).unwrap())
        .unwrap();
}

/// Linux has no import libraries, so this is a libsl2.so whose functions do nothing.
fn stub_library(def: &str, out: &Path) {
    let source = out.join("sl2_stub.c");
    let symbols = exports(def).map(|(name, is_data)| match is_data {
        true => format!("void* {name};\n"),
        false => format!("void {name}(void) {{}}\n"),
    });
    fs::write(&source, symbols.collect::<String>()).unwrap();

    let status = cc::Build::new()
        .get_compiler()
        .to_command()
        .args(["-shared", "-fPIC", "-nostdlib", "-Wl,-soname,libsl2.so", "-o"])
        .arg(out.join("libsl2.so"))
        .arg(source)
        .status()
        .expect("a C compiler is needed to link to sl2");
    assert!(status.success(), "the C compiler failed");
}

fn text_stub(def: &str, out: &Path) {
    let symbols: Vec<_> = exports(def).map(|(name, _)| format!("_{name}")).collect();
    let stub = format!(
        "--- !tapi-tbd\n\
         tbd-version: 4\n\
         targets: [ x86_64-macos, arm64-macos ]\n\
         install-name: '@rpath/libsl2.dylib'\n\
         exports:\n  \
           - targets: [ x86_64-macos, arm64-macos ]\n    \
             symbols: [ {} ]\n\
         ...\n",
        symbols.join(", ")
    );
    fs::write(out.join("libsl2.tbd"), stub).unwrap();
}

/// The names in sl2.def, and whether each is a variable.
fn exports(def: &str) -> impl Iterator<Item = (&str, bool)> {
    def.lines().skip_while(|line| line.trim() != "EXPORTS").skip(1).filter_map(|line| {
        let mut words = line.split_whitespace();
        Some((words.next()?, words.next() == Some("DATA")))
    })
}
