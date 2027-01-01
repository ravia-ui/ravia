"""DX2 Wave 6 (Step 3.2) independence acceptance fixtures for paint, snapping, RTL, GPU, software, Apple, Three."""

from acceptance import AcceptanceFixture, _apply_disposable_edit, edited, swap

W6_NATIVE_SUITES = frozenset({
    "test.native.paint", "test.native.gpu", "test.native.gpu.three", "test.native.software",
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
            also_forbidden=frozenset({"rust.coverage.default", "rust.coverage.three", "rust.coverage.m6b"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.paint"}),
            forbidden_quick_checks=(all_suites - {"test.native.paint"}) | {"rust.coverage.default", "rust.coverage.three"},
            required_integration_extras=frozenset({"rust.coverage.default", "rust.coverage.three", "rust.software-optout", "native.modes", "aot.M14", "aot.M16"}),
        ))
        out.append(edited(
            "paint-public",
            "Public signature change in ravia_paint widens to renderers, coverage, and managed consumers",
            tree, paint_rs, swap("pub const THEME_COLOR_ID_SURFACE: u16 = 2;", "pub const THEME_COLOR_ID_SURFACE: u16 = 3;"),
            required={"fmt.rust", "test.native.paint", "test.native.gpu", "test.native.software",
                      "rust.lint.default", "rust.lint.no-software", "rust.lint.three",
                      "rust.coverage.default", "rust.coverage.three", "test.engine", "test.rendering", "test.macos", "test.three"},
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
            forbidden_quick_checks=(all_suites - {"test.native.geometry"}) | {"rust.coverage.default", "rust.coverage.three"},
            required_integration_extras=frozenset({"rust.coverage.default", "rust.coverage.three", "rust.software-optout", "native.modes", "aot.M0", "aot.M14", "aot.M16"}),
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
            also_forbidden=frozenset({"rust.coverage.three", "rust.coverage.m6b"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.frame"}),
            forbidden_quick_checks=(all_suites - {"test.native.frame"}) | {"rust.coverage.default", "rust.coverage.three"},
            required_integration_extras=frozenset({"rust.coverage.three", "rust.software-optout", "native.modes"}),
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
            also_forbidden=frozenset({"rust.coverage.default", "rust.coverage.three", "rust.coverage.m6b"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.software"}),
            forbidden_quick_checks=(all_suites - {"test.native.software"}) | {"rust.coverage.default", "rust.coverage.three"},
            required_integration_extras=frozenset({"rust.coverage.default", "rust.software-optout", "native.modes", "aot.M14", "aot.M16"}),
        ))

    # 5. ravia_gpu private, private macOS vs shared Apple, and Three feature route
    gpu_rs = "native/ravia_gpu/src/headless.rs"
    if gpu_rs in tree.files and "test.native.gpu" in checks:
        out.append(edited(
            "gpu-private",
            "Private ravia_gpu edit runs GPU standalone in quick and GPU/viewport/parity consumers in affected",
            tree, gpu_rs, note,
            required={"fmt.rust", "test.native.gpu", "test.native.consumers", "test.engine", "test.rendering", "test.samples.m14"},
            siblings=all_suites,
            also_forbidden=frozenset({"rust.coverage.default", "rust.coverage.three", "rust.coverage.m6b"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.gpu"}),
            forbidden_quick_checks=(all_suites - {"test.native.gpu"}) | {"rust.coverage.default", "rust.coverage.three"},
            required_integration_extras=frozenset({"rust.coverage.default", "rust.coverage.three", "rust.software-optout", "native.modes", "aot.desktop", "aot.mobile-android", "aot.mobile-ios"}),
        ))

    macos_rs = "native/ravia_gpu/src/platform/apple/macos.rs"
    if macos_rs in tree.files and "test.native.gpu" in checks:
        out.append(edited(
            "gpu-macos-private",
            "Private macOS surface/EDR edit selects macOS Metal/host checks and forbids iOS/Android/Windows/Linux",
            tree, macos_rs, note,
            required={"fmt.rust", "test.native.gpu", "test.native.consumers", "test.macos", "test.rendering", "test.integration"},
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
            required={"fmt.rust", "test.native.gpu", "test.native.consumers", "test.macos", "test.rendering", "test.integration"},
            siblings=all_suites,
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.gpu"}),
            required_integration_extras=frozenset({"aot.desktop", "build.ios", "aot.mobile-ios", "rust.mobile", "native.modes"}),
            forbidden_integration_extras=frozenset({"build.android", "aot.mobile-android"}),
        ))

    three_rs = "native/ravia_gpu/src/three_producer.rs"
    if three_rs in tree.files and "test.native.gpu.three" in checks:
        out.append(edited(
            "gpu-three-producer-private",
            "Private Three producer edit runs ravia_gpu with FEATURES=three without software or sibling suites",
            tree, three_rs, note,
            required={"fmt.rust", "test.native.gpu.three", "rust.lint.three", "rust.coverage.three",
                      "test.three", "test.samples.m10", "test.three.video", "test.rendering"},
            siblings=all_suites,
            also_forbidden=frozenset({"rust.coverage.default", "rust.coverage.m6b"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.rust", "test.native.gpu.three"}),
            forbidden_quick_checks=(all_suites - {"test.native.gpu.three"}) | {"rust.coverage.default"},
            required_integration_extras=frozenset({"native.three-flavour", "aot.M10", "aot.mobile-android", "aot.mobile-ios", "package.verify-three"}),
        ))

    return out
