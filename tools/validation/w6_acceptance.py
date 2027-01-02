"""DX2 Wave 6 (Step 3.2) independence acceptance fixtures for paint, snapping, RTL, GPU, software, Apple, Three."""

from acceptance import AcceptanceFixture, _apply_disposable_edit, edited, swap

W6_NATIVE_SUITES = frozenset({
    "test.native.paint", "test.native.gpu", "test.native.three", "test.native.software",
})


def renderer_fixtures(checks, tree, all_suites):
    """Frozen required/forbidden bounds for Step 3.2 extracted native layers and platform routes."""
    out = []
    note = lambda s: s + "\n// Disposable W6 fixture edit.\n"

    # 1. ravia_paint private & public
    paint_rs = "native/ravia_paint/src/paint_common.rs"
    if paint_rs in tree.files and "test.native.paint" in checks:
        out.append(edited(
            "paint-private",
            "Private ravia_paint edit runs paint standalone in quick and paint+gpu+software+consumers in affected",
            tree, paint_rs, note,
            required={"fmt.rust", "test.native.paint", "test.native.gpu", "test.native.software",
                      "test.native.consumers", "test.engine", "test.rendering", "test.samples.m14"},
            siblings=all_suites,
            also_forbidden=frozenset({"rust.coverage.default", "rust.coverage.m6b"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.paint"}),
            forbidden_quick_checks=(all_suites - {"test.native.paint"}) | {"rust.coverage.default"},
            required_integration_extras=frozenset({"rust.coverage.default", "native.modes", "aot.M14", "aot.M16"}),
        ))
        out.append(edited(
            "paint-public",
            "Public signature change in ravia_paint widens to renderers, coverage, and managed consumers",
            tree, paint_rs, swap("pub const THEME_COLOR_ID_SURFACE: u16 = 2;", "pub const THEME_COLOR_ID_SURFACE: u16 = 3;"),
            required={"fmt.rust", "test.native.paint", "test.native.gpu", "test.native.software",
                      "rust.lint.default",
                      "rust.coverage.default", "test.engine", "test.rendering", "test.macos", "test.three"},
            siblings=frozenset({"test.native.geometry", "rust.lint.m6b", "rust.coverage.m6b", "model.test"}),
            required_scope="public_surface",
        ))

    # 2. Shared pixel snapping in ravia_geometry (distinct from overlay.rs)
    snap_rs = "native/ravia_geometry/src/snap.rs"
    if snap_rs in tree.files and "test.native.paint" in checks:
        out.append(edited(
            "geometry-snap-private",
            "Shared pixel snapping edit in ravia_geometry reaches paint, GPU, software, layout, and pixel parity",
            tree, snap_rs, swap(".round()", ".floor()"),
            required={"fmt.rust", "test.native.geometry", "test.native.paint", "test.native.gpu",
                      "test.native.software", "test.native.layout", "test.native.consumers", "test.engine", "test.rendering", "test.samples.m14"},
            siblings=all_suites,
            also_forbidden=frozenset({"rust.coverage.m6b", "model.test"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.geometry"}),
            required_quick_filters={"test.native.geometry": frozenset({"snap"})},
            forbidden_quick_checks=(all_suites - {"test.native.geometry"}) | {"rust.coverage.default"},
            required_integration_extras=frozenset({"rust.coverage.default", "native.modes", "aot.M0", "aot.M14", "aot.M16"}),
        ))

    # 3. ravia_frame resolve_node_rtl (private vs public)
    dir_rs = "native/ravia_frame/src/direction.rs"
    if dir_rs in tree.files and "test.native.gpu" in checks:
        out.append(edited(
            "frame-direction-private",
            "Private edit in ravia_frame/src/direction.rs reaches layout, GPU, software, and RTL consumers",
            tree, dir_rs, note,
            required={"fmt.rust", "test.native.frame", "test.native.layout", "test.native.gpu", "test.native.software",
                      "test.native.consumers", "test.engine", "test.rendering", "test.integration", "test.samples.m14"},
            siblings=all_suites,
            also_forbidden=frozenset({"rust.coverage.m6b"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.frame"}),
            forbidden_quick_checks=(all_suites - {"test.native.frame"}) | {"rust.coverage.default"},
            required_integration_extras=frozenset({"native.modes"}),
        ))

    # 4. ravia_software private (zero GPU/wgpu)
    sw_rs = "native/ravia_software/src/damage.rs"
    if sw_rs in tree.files and "test.native.software" in checks:
        out.append(edited(
            "software-private",
            "Private ravia_software edit runs standalone software tests without GPU/wgpu and software parity consumers",
            tree, sw_rs, note,
            required={"fmt.rust", "test.native.software", "test.native.consumers", "test.engine", "test.rendering", "test.tools", "test.samples.m14"},
            siblings=all_suites,
            also_forbidden=frozenset({"rust.coverage.default", "rust.coverage.m6b"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.software"}),
            forbidden_quick_checks=(all_suites - {"test.native.software"}) | {"rust.coverage.default"},
            required_integration_extras=frozenset({"rust.coverage.default", "native.modes", "aot.M14", "aot.M16"}),
        ))

    # 5. ravia_gpu private, private macOS vs shared Apple, generic dynamic conversion, ravia_three, and façade Three producer
    gpu_rs = "native/ravia_gpu/src/headless.rs"
    if gpu_rs in tree.files and "test.native.gpu" in checks:
        out.append(edited(
            "gpu-private",
            "Private ravia_gpu edit runs GPU standalone in quick and GPU/viewport/parity consumers in affected",
            tree, gpu_rs, note,
            required={"fmt.rust", "test.native.gpu", "test.native.consumers", "test.engine", "test.rendering", "test.samples.m14"},
            siblings=all_suites,
            also_forbidden=frozenset({"rust.coverage.default", "rust.coverage.m6b"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.gpu"}),
            forbidden_quick_checks=(all_suites - {"test.native.gpu"}) | {"rust.coverage.default"},
            required_integration_extras=frozenset({"rust.coverage.default", "native.modes", "aot.desktop", "aot.mobile-android", "aot.mobile-ios"}),
        ))

    macos_rs = "native/ravia_gpu/src/platform/apple/macos.rs"
    if macos_rs in tree.files and "test.native.gpu" in checks:
        out.append(edited(
            "gpu-macos-private",
            "Private macOS surface/EDR edit selects macOS Metal/host checks and forbids iOS/Android/Windows/Linux",
            tree, macos_rs, note,
            required={"fmt.rust", "test.native.gpu", "test.native.consumers", "test.macos", "test.engine", "test.integration"},
            siblings=all_suites,
            also_forbidden=frozenset({"build.ios", "build.ios-three", "aot.mobile-ios", "compile.timeout-ios-Window", "compile.timeout-ios-Embedded", "build.android", "aot.mobile-android", "rust.mobile"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.gpu"}),
            forbidden_quick_checks=(all_suites - {"test.native.gpu"}) | {"build.ios", "aot.mobile-ios", "rust.coverage.default"},
            required_integration_extras=frozenset({"aot.desktop", "native.modes"}),
            forbidden_integration_extras=frozenset({"build.ios", "build.ios-three", "aot.mobile-ios", "build.android", "aot.mobile-android", "rust.mobile"}),
        ))

    apple_rs = "native/ravia_gpu/src/platform/apple/surface.rs"
    if apple_rs in tree.files and "test.native.gpu" in checks:
        out.append(edited(
            "gpu-apple-shared",
            "Shared Apple surface edit selects both macOS and iOS while excluding Android-only extras",
            tree, apple_rs, note,
            required={"fmt.rust", "test.native.gpu", "test.native.consumers", "test.macos", "test.engine", "test.integration"},
            siblings=all_suites,
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.gpu"}),
            required_integration_extras=frozenset({"aot.desktop", "build.ios", "aot.mobile-ios", "rust.mobile", "native.modes"}),
            forbidden_integration_extras=frozenset({"build.android", "aot.mobile-android"}),
        ))

    dyn_rs = "native/ravia_gpu/src/dynamic_convert.rs"
    if dyn_rs in tree.files and "test.native.gpu" in checks:
        out.append(edited(
            "gpu-dynamic-convert-private",
            "Private dynamic conversion edit in ravia_gpu runs ravia_gpu standalone in quick and dynamic FFI + Three.Video consumers in affected",
            tree, dyn_rs, note,
            required={"fmt.rust", "test.native.gpu", "test.native.consumers", "test.three.video"},
            siblings=all_suites,
            also_forbidden=frozenset({"rust.coverage.default", "rust.coverage.m6b"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.gpu"}),
            forbidden_quick_checks=(all_suites - {"test.native.gpu"}) | {"rust.coverage.default"},
            required_affected_filters={"test.native.consumers": frozenset({"ffi_three::tests_dynamic::"})},
            required_integration_extras=frozenset({"rust.coverage.default", "aot.M10", "aot.mobile-android", "aot.mobile-ios", "package.verify-three"}),
        ))

    three_scene_rs = "native/ravia_three/src/scene.rs"
    if three_scene_rs in tree.files and "test.native.three" in checks:
        out.append(edited(
            "three-scene-private",
            "Private ravia_three scene edit runs standalone ravia_three in quick without ravia_gpu or ravia_software, and Three/façade consumers in affected",
            tree, three_scene_rs, note,
            required={"fmt.rust", "test.native.three", "test.native.consumers", "test.three", "test.samples.m10"},
            siblings=all_suites,
            also_forbidden=frozenset({"rust.coverage.default", "rust.coverage.m6b"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.three"}),
            required_quick_filters={"test.native.three": frozenset({"tests_scene::"})},
            forbidden_quick_checks=(all_suites - {"test.native.three"}) | {"rust.coverage.default"},
            required_affected_filters={"test.native.consumers": frozenset({"tests_three_producer::", "ffi_three::tests::"})},
            required_integration_extras=frozenset({"rust.coverage.default", "aot.M10", "aot.mobile-android", "aot.mobile-ios", "package.pack", "package.pack-optional", "package.verify", "package.verify-three"}),
        ))

    facade_three_rs = "native/ravia_native/src/three_producer.rs"
    if facade_three_rs in tree.files and "test.native.consumers" in checks:
        out.append(edited(
            "facade-three-producer-private",
            "Private Three viewport producer edit in ravia_native façade runs façade producer tests in quick and Three/viewport consumers in affected",
            tree, facade_three_rs, note,
            required={"fmt.rust", "test.native.consumers", "test.three", "test.samples.m10", "test.three.video", "test.rendering"},
            siblings=all_suites,
            also_forbidden=frozenset({"rust.coverage.default", "rust.coverage.m6b"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.consumers"}),
            required_quick_filters={"test.native.consumers": frozenset({"tests_three_producer::", "ffi_three::tests::submit_validates_and_draws_through_the_three_producer"})},
            forbidden_quick_checks=(all_suites - {"test.native.consumers"}) | {"rust.coverage.default"},
            required_integration_extras=frozenset({"rust.coverage.default", "aot.M10", "aot.mobile-android", "aot.mobile-ios", "package.verify-three"}),
        ))

    return out
