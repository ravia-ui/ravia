use std::path::PathBuf;

fn main() {
    println!("cargo:rerun-if-changed=src/hotpath.rs");
    let out_dir = PathBuf::from(std::env::var_os("OUT_DIR").expect("OUT_DIR must be set by Cargo"));
    let out_file = out_dir.join("NativeMethods.cs");

    csbindgen::Builder::default()
        .input_extern_file("src/hotpath.rs")
        .csharp_dll_name("ravia_m6b_fixture")
        .csharp_namespace("Ravia.Samples.M6b.Native.HotPath")
        .csharp_class_name("NativeHotPath")
        .csharp_use_function_pointer(true)
        .generate_csharp_file(out_file)
        .expect("csbindgen generation failed");
}
