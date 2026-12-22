//! Compiles the vendored Basis Universal transcoder and Zstd decoder (plan m10c F3a-3 3b, K3) when the `basisu`
//! feature is on. Own wrappers in `third_party/` reroute their allocations to the job arena (K17).

fn main() {
    #[cfg(feature = "basisu")]
    basisu();
}

#[cfg(feature = "basisu")]
fn basisu() {
    let target = std::env::var("TARGET").unwrap_or_default();
    println!("cargo:rerun-if-changed=third_party");
    let common = |b: &mut cc::Build| {
        b.include("third_party")
            .define("NDEBUG", None)
            .opt_level(2)
            .warnings(false)
            .flag_if_supported("-fvisibility=hidden");
    };
    // The wrapper translation unit alone is built with C++ exceptions: a vendored container abort throws to the
    // entry point (K17), so the vendored frames unwind and free their arena blocks. Every entry point catches
    // everything, so no exception reaches Rust.
    let mut cpp = cc::Build::new();
    common(&mut cpp);
    cpp.cpp(true).file("third_party/ravia_basisu.cpp");
    if target.contains("msvc") {
        cpp.flag("/std:c++17").flag("/EHsc").flag("/GR-");
    } else {
        cpp.flag("-std=c++17")
            .flag("-fexceptions")
            .flag("-fno-rtti")
            .flag_if_supported("-fvisibility-inlines-hidden");
    }
    if std::env::var_os("RAVIA_BASISU_FULL_INIT").is_some() {
        cpp.define("RAVIA_BASISU_FULL_INIT", "1");
    }
    println!("cargo:rerun-if-env-changed=RAVIA_BASISU_FULL_INIT");
    if target.contains("android") {
        cpp.cpp_link_stdlib("c++_static");
    } else if target.contains("apple") {
        cpp.cpp_link_stdlib("c++");
    }
    cpp.compile("ravia_basisu");
    if target.contains("android") {
        println!("cargo:rustc-link-lib=c++abi");
    }
    let mut c = cc::Build::new();
    common(&mut c);
    c.file("third_party/ravia_zstd.c").compile("ravia_zstd");
}
