"""Frozen independence acceptance fixtures (DX2 section 6, B8) and how a plan is judged against them.

Write the required and forbidden sets before running the planner on a new route. A fixture describes what
the route must do, not what it does today.
"""

from dataclasses import dataclass, field, replace

import results


@dataclass(frozen=True)
class AcceptanceFixture:
    """Frozen required/forbidden bounds for a migrated independence route (DX2 §6 / B8)."""
    id: str
    description: str
    paths: tuple
    edits: dict = field(default_factory=dict)
    expected_mode: str = "affected"
    required_affected_checks: frozenset = frozenset()
    forbidden_affected_checks: frozenset = frozenset()
    required_affected_nodes: frozenset = frozenset()
    forbidden_affected_nodes: frozenset = frozenset()
    required_integration_extras: frozenset = frozenset()
    forbidden_integration_extras: frozenset = frozenset()
    required_quick_checks: frozenset = frozenset()
    forbidden_quick_checks: frozenset = frozenset()
    required_affected_filters: dict = field(default_factory=dict)  # suite -> exactly these terms, never all cases
    required_quick_filters: dict = field(default_factory=dict)
    forbidden_quick_filters: dict = field(default_factory=dict)
    require_unfiltered_quick: frozenset = frozenset()
    require_whole_affected: frozenset = frozenset()  # suites that must run without a filter
    require_public_surface_widening: bool = False
    required_scope: str | None = None  # how every edited file must be classified


def _apply_disposable_edit(tree, path, fn):
    raw = tree.read([path]).get(path)
    if raw is None:
        return None, None
    before = raw.decode("utf-8-sig")
    after = fn(before)
    if after == before:
        raise ValueError(f"Disposable fixture edit produced no change for {path}")
    return before, after


def default_acceptance_fixtures(manifest, tree):
    """Frozen independence acceptance fixtures for migrated DX2 routes."""
    checks = manifest["checks"]
    fixtures = []

    if "samples/Ravia.Samples.M0/Program.cs" in tree.files:
        fixtures.append(AcceptanceFixture(
            id="m0-app-only",
            description="M0 app-only edit selects M0 build/AOT and forbids framework unit suites",
            paths=("samples/Ravia.Samples.M0/Program.cs",),
            required_affected_checks=frozenset({"fmt.managed", "build.strict"}),
            forbidden_affected_checks=frozenset({
                "test.rendering", "test.portable", "test.maps", "test.maplibre",
                "test.compiler", "test.language-server", "test.web", "test.three",
                "test.macos", "rust.coverage.default", "rust.coverage.three",
                "test.integration", "test.sqlite", "test.rust", "test.native.frame",
            }),
            required_affected_nodes=frozenset({"samples/Ravia.Samples.M0/Ravia.Samples.M0.csproj"}),
            forbidden_affected_nodes=frozenset({
                "src/Ravia/Ravia.csproj", "src/Ravia.Gpu/Ravia.Gpu.csproj", "src/Ravia.Host/Ravia.Host.csproj",
            }),
            required_integration_extras=frozenset({"aot.M0"}),
            required_quick_checks=frozenset({"fmt.managed", "build.strict"}),
            forbidden_quick_checks=frozenset({"test.rendering", "test.portable", "test.maps", "test.web"}),
        ))

    wmp = "src/Ravia.Maps/WebMercatorProjection.cs"
    if wmp in tree.files and "test.maps" in checks:
        wmp_priv = _apply_disposable_edit(
            tree, wmp,
            lambda s: s.replace(
                "double wrapped = ((longitude + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;\n"
                "        return wrapped == 180.0 ? -180.0 : wrapped;",
                "double wrappedLon = ((longitude + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;\n"
                "        return wrappedLon == 180.0 ? -180.0 : wrappedLon;",
            ),
        )
        fixtures.append(AcceptanceFixture(
            id="maps-projection-private",
            description="Private rename of local `wrapped` in WebMercatorProjection stays scoped to Maps, MapLibre, and ManagedOnly Web MapLibre projection consumers",
            paths=(wmp,),
            edits={wmp: wmp_priv},
            required_affected_checks=frozenset({"fmt.managed", "test.maps", "test.maplibre", "test.web"}),
            required_affected_filters={"test.web": frozenset({
                "FullyQualifiedName~LaneDW5bMapLibreAndMapsTests",
                "FullyQualifiedName~Step34MapsWebBoundaryTests",
                "FullyQualifiedName~Wave5CWebMediaCoverageTests",
            })},
            forbidden_affected_checks=frozenset({
                "test.rendering", "test.portable", "test.macos", "test.three",
                "test.compiler", "test.language-server", "rust.coverage.default",
            }),
            forbidden_affected_nodes=frozenset({"src/Ravia/Ravia.csproj", "src/Ravia.Gpu/Ravia.Gpu.csproj"}),
            required_integration_extras=frozenset({"aot.M5c2", "web.parity"}),
            required_quick_checks=frozenset({"fmt.managed", "test.maps"}),
            forbidden_quick_checks=frozenset({
                "test.rendering", "test.portable", "test.maplibre", "test.web", "test.three", "test.macos",
            }),
            required_quick_filters={"test.maps": frozenset({
                "FullyQualifiedName~M5c1MapsProjectionGpxTests.WebMercator",
            })},
            forbidden_quick_filters={"test.maps": frozenset({
                "FullyQualifiedName~M5c1MapsProjectionGpxTests.PolylineSimplifier",
            })},
        ))

        wmp_pub = _apply_disposable_edit(
            tree, wmp,
            lambda s: s.replace("public const int DefaultTileSize = 256;", "public const int DefaultTileSize = 512;"),
        )
        fixtures.append(AcceptanceFixture(
            id="maps-projection-public-const",
            description="Changing public const DefaultTileSize=512 widens to all consumers",
            paths=(wmp,),
            edits={wmp: wmp_pub},
            required_affected_checks=frozenset({"fmt.managed", "test.maps", "test.maplibre", "test.rendering", "test.web"}),
            required_affected_nodes=frozenset({
                "src/Ravia.Maps/Ravia.Maps.csproj",
                "src/Ravia.MapLibre/Ravia.MapLibre.csproj",
                "samples/Ravia.Samples.M5c2/Ravia.Samples.M5c2.csproj",
            }),
            required_integration_extras=frozenset({"aot.M5c2", "web.parity", "package.verify"}),
            required_quick_checks=frozenset({"fmt.managed", "test.maps"}),
            require_unfiltered_quick=frozenset({"test.maps"}),
            require_public_surface_widening=True,
        ))

    poly = "src/Ravia.Maps/Gpx/PolylineSimplifier.cs"
    if poly in tree.files and "test.maps" in checks:
        poly_priv = _apply_disposable_edit(
            tree, poly,
            lambda s: s.replace("if (points.Length", "// private comment\n        if (points.Length", 1)
            if "if (points.Length" in s else s + "\n// private body note\n",
        )
        fixtures.append(AcceptanceFixture(
            id="maps-polyline-stress-private",
            description="Private PolylineSimplifier edit selects polyline stress in quick and M5c1MapsRenderingTests in affected without MapLibre",
            paths=(poly,),
            edits={poly: poly_priv},
            required_affected_checks=frozenset({"fmt.managed", "test.maps", "test.rendering"}),
            forbidden_affected_checks=frozenset({"test.maplibre", "test.portable", "test.three", "test.web"}),
            required_affected_filters={"test.rendering": frozenset({
                "FullyQualifiedName~M5c1MapsRenderingTests",
            })},
            required_quick_checks=frozenset({"fmt.managed", "test.maps"}),
            forbidden_quick_checks=frozenset({"test.maplibre", "test.rendering", "test.portable", "test.three", "test.web"}),
            required_quick_filters={"test.maps": frozenset({
                "FullyQualifiedName~M5c1MapsProjectionGpxTests.PolylineSimplifier",
            })},
            forbidden_quick_filters={"test.maps": frozenset({
                "FullyQualifiedName~M5c1MapsProjectionGpxTests.WebMercator",
            })},
        ))

    tile = "src/Ravia.Maps/Tiles/MemoryMapTileCache.cs"
    if tile in tree.files and "test.maps" in checks:
        fixtures.append(AcceptanceFixture(
            id="maps-tiles-focus",
            description="Maps Tiles edit selects portable maps-tiles tests alongside retained native-decode test",
            paths=(tile,),
            required_affected_checks=frozenset({"fmt.managed", "test.maps", "test.rendering"}),
            required_quick_checks=frozenset({"fmt.managed", "test.maps", "test.rendering"}),
            required_quick_filters={"test.maps": frozenset({
                "FullyQualifiedName~M5c1MapsProjectionGpxTests.MapController_AndTileSources",
                "FullyQualifiedName~M5c1MapsProjectionGpxTests.TileCacheAndHttpSource",
            })},
        ))

    ml_filter = "src/Ravia.MapLibre/MapLibreFilterEvaluator.cs"
    if ml_filter in tree.files and "test.maplibre" in checks:
        ml_priv = _apply_disposable_edit(
            tree, ml_filter,
            lambda s: s + "\n// private comment\n",
        )
        fixtures.append(AcceptanceFixture(
            id="maplibre-fake-provider-private",
            description="Private MapLibreFilterEvaluator edit selects fake provider tests, and the one component class that calls it, without Maps/GPU/OS",
            paths=(ml_filter,),
            edits={ml_filter: ml_priv},
            required_affected_checks=frozenset({"fmt.managed", "test.maplibre", "test.rendering"}),
            required_affected_filters={"test.rendering": frozenset({
                "FullyQualifiedName~M5c3bMapLibreTier2ComponentTests",
            })},
            forbidden_affected_checks=frozenset({
                "test.maps", "test.portable", "test.three", "test.macos", "test.web",
            }),
            required_quick_checks=frozenset({"fmt.managed", "test.maplibre"}),
            forbidden_quick_checks=frozenset({
                "test.rendering", "test.maps", "test.portable", "test.three", "test.macos", "test.web",
            }),
            required_quick_filters={"test.maplibre": frozenset({
                "FullyQualifiedName~M5c3aMapLibreTier1NativeTests",
            })},
        ))

    pkt = "src/Ravia/Arena/FramePacket.cs"
    if pkt in tree.files:
        fixtures.append(AcceptanceFixture(
            id="shared-contract-frame-packet",
            description="Shared FramePacket contract widens to all producers and consumers (no private shortcut)",
            paths=(pkt,),
            required_affected_checks=frozenset({
                "fmt.managed", "test.portable", "test.rendering", "test.maps",
                "test.maplibre", "test.web", "test.three", "test.compiler",
                "rust.coverage.default", "rust.coverage.three",
                *(("test.native.frame",) if "test.native.frame" in checks else ()),
                *(("test.native.layout",) if "test.native.layout" in checks else ()),
                *(ck for ck in ("test.native.images", "test.native.text", "test.engine") if ck in checks),
            }),
            forbidden_affected_checks=frozenset({"test.native.geometry"}),
            required_integration_extras=frozenset({"aot.M0", "aot.M16", "native.modes"}),
        ))

    rb = "src/Ravia.Controls/Inputs/RadioButton.cs"
    if rb in tree.files:
        def _extract_rb_helper(src):
            idx = src.rfind("}")
            body = src[:idx].replace(
                "_scope.Coordinator.Upsert(Id, RootKey, Value, Disabled || _scope.GroupDisabled, ElementNode.NoneIndex);",
                "_scope.Coordinator.Upsert(Id, RootKey, Value, IsEffectivelyDisabled(), ElementNode.NoneIndex);",
            )
            return body + "\n    private bool IsEffectivelyDisabled() => Disabled || _scope.GroupDisabled;\n" + src[idx:]

        rb_priv = _apply_disposable_edit(tree, rb, _extract_rb_helper)
        ctrl_suite = "test.controls" if "test.controls" in checks else "test.portable"
        ctrl_forbidden = frozenset({
            "test.rendering", "test.maps", "test.maplibre", "test.three", "test.macos",
            "test.compiler", "test.language-server", "test.web",
            "rust.coverage.default", "rust.coverage.three",
            *(("test.runtime",) if "test.runtime" in checks else ()),
        })
        fixtures.append(AcceptanceFixture(
            id="radiobutton-private-helper",
            description="Private helper extraction in RadioButton runs its suite and the classes that use the control, "
                        "and forbids sibling/GPU/OS suites",
            paths=(rb,),
            edits={rb: rb_priv},
            required_affected_checks=frozenset({"fmt.managed", ctrl_suite, "test.controls.rendering", "test.portable", "test.rendering", "test.integration", "test.samples.m16"}),
            forbidden_affected_checks=ctrl_forbidden - {"test.rendering"},
            required_affected_filters={
                "test.controls.rendering": frozenset({"FullyQualifiedName~LaneCW5aControlsAriaAndKeyboardTests"}),
                "test.rendering": frozenset(f"FullyQualifiedName~{name}" for name in (
                    "LaneCM16ControlAdoptionTests", "LaneCW2ReviewRegressionTests", "LaneCW2TabsRadioSliderTests",
                    "LaneCW2ZeroGcTests", "LaneCW7aControlsSoftwareParityTests")),
                "test.portable": frozenset({"FullyQualifiedName~LaneCM16ControlAdoptionTests"}),
                "test.integration": frozenset({"FullyQualifiedName~LaneCW2PickersAndShowcaseTests"}),
                "test.samples.m16": frozenset({"FullyQualifiedName~LaneCM16ControlAdoptionTests"}),
            },
            required_quick_checks=frozenset({"fmt.managed", ctrl_suite}),
            forbidden_quick_checks=ctrl_forbidden,
        ))

        rb_pub = _apply_disposable_edit(
            tree, rb,
            lambda s: s.replace("public bool Disabled { get; set; }", "public bool IsDisabled { get; set; }"),
        )
        fixtures.append(AcceptanceFixture(
            id="radiobutton-public-rename-disabled",
            description="Renaming [Parameter] public bool Disabled widens to compiler/markup and all consumers",
            paths=(rb,),
            edits={rb: rb_pub},
            required_affected_checks=frozenset({
                "fmt.managed", "test.compiler", "test.portable", "test.rendering", "test.web", "test.samples.m10",
            }),
            forbidden_affected_checks=frozenset({"test.three"}),
            required_affected_nodes=frozenset({
                "src/Ravia.Controls/Ravia.Controls.csproj",
                "src/Ravia.A2Ui/Ravia.A2Ui.csproj",
                "tests/Ravia.Compiler.Tests/Ravia.Compiler.Tests.csproj",
            }),
            required_integration_extras=frozenset({"aot.M4b", "aot.M16", "web.e2e", "package.verify"}),
            required_quick_checks=frozenset({"fmt.managed", ctrl_suite}),
            require_unfiltered_quick=frozenset({ctrl_suite}),
            require_public_surface_widening=True,
        ))

    overlay_rs = "native/ravia_geometry/src/overlay.rs"
    if overlay_rs in tree.files and "test.native.geometry" in checks:
        overlay_priv = _apply_disposable_edit(
            tree, overlay_rs,
            lambda s: s + "\n// private overlay implementation note\n",
        )
        fixtures.append(AcceptanceFixture(
            id="overlay-placement-private",
            description="Private overlay placement edit in ravia_geometry runs geometry tests in quick without wgpu, and geometry, default engine parity and OverlayPortalTests in affected without unrelated suites",
            paths=(overlay_rs,),
            edits={overlay_rs: overlay_priv},
            required_affected_checks=frozenset({
                "fmt.rust", "test.native.geometry", "rust.coverage.default", "test.rendering",
            }),
            required_affected_filters={"test.rendering": frozenset({"FullyQualifiedName~OverlayPortalTests"})},
            forbidden_affected_checks=frozenset({
                "test.maps", "test.maplibre", "test.compiler", "test.language-server",
                "test.three", "test.web", "test.runtime", "test.controls", "rust.coverage.three",
                "test.native.frame",
            }),
            required_integration_extras=frozenset({"rust.coverage.three", "rust.software-optout", "native.modes"}),
            required_quick_checks=frozenset({"fmt.rust", "test.native.geometry"}),
            forbidden_quick_checks=frozenset({
                "rust.coverage.default", "rust.coverage.three",
                "test.rendering", "test.maps", "test.maplibre", "test.three", "test.web", "test.runtime", "test.controls",
            }),
        ))
        overlay_pub = _apply_disposable_edit(
            tree, overlay_rs,
            lambda s: s.replace("pub const PLACEMENT_BOTTOM_START: u8 = 1;", "pub const PLACEMENT_BOTTOM_START: u8 = 99;"),
        )
        fixtures.append(AcceptanceFixture(
            id="overlay-placement-public-const",
            description="Changing public placement constant in ravia_geometry widens to native engine and consumer suites",
            paths=(overlay_rs,),
            edits={overlay_rs: overlay_pub},
            required_affected_checks=frozenset({
                "fmt.rust", "test.native.geometry", "rust.coverage.default", "rust.coverage.three", "test.rendering",
                *(("test.native.frame",) if "test.native.frame" in checks else ()),
            }),
            required_quick_checks=frozenset({"fmt.rust", "test.native.geometry"}),
            require_public_surface_widening=True,
        ))

    import w6_acceptance
    fixtures += frame_fixtures(checks, tree) + layout_fixtures(checks, tree) + service_fixtures(checks, tree) + w6_acceptance.renderer_fixtures(checks, tree, SUITES) + suite_fixtures(checks, tree) + sample_selector_fixtures(checks, tree)

    hidpi_cs = "src/Ravia/Layout/HiDpiSnap.cs"
    if hidpi_cs in tree.files and "test.runtime" in checks:
        hidpi_priv = _apply_disposable_edit(
            tree, hidpi_cs,
            lambda s: s + "\n// private layout comment\n",
        )
        moved = {suite: _managed_terms(names) for suite, names in MOVED.items()}
        fixtures.append(AcceptanceFixture(
            id="runtime-hidpi-private",
            description="Private HiDpiSnap edit runs Ravia.Runtime.Tests first, then everything that was in Ravia.Tests before the split: "
                        "ten suites whole, and the moved cases of five others. The affected route is therefore not independent",
            paths=(hidpi_cs,),
            edits={hidpi_cs: hidpi_priv},
            required_affected_checks=frozenset({
                "fmt.managed", "test.runtime", "test.portable", "test.controls", *SPLIT, *MOVED,
            }),
            require_whole_affected=SPLIT | {"test.controls"},
            required_affected_filters=moved,
            forbidden_affected_checks=frozenset({
                "test.native.geometry", "test.maps", "test.three", "test.language-server",
                "rust.coverage.default", "rust.coverage.three",
            }),
            required_quick_checks=frozenset({"fmt.managed", "test.runtime"}),
            forbidden_quick_checks=frozenset({
                "test.native.geometry", "test.maps", "test.maplibre", "test.three", "test.web",
            }) | SPLIT,
            required_quick_filters={"test.runtime": frozenset({
                "FullyQualifiedName~HiDpiSnapAndStyleTests",
            })},
        ))

    import w4_acceptance
    import w4_lane_c_acceptance
    import w7_acceptance
    fixtures += (
        web_map_fixtures(checks, tree)
        + w4_acceptance.controls_navigation_richtext_fixtures(checks, tree, SUITES)
        + w4_acceptance.media_fixtures(checks, tree, SUITES)
        + w4_lane_c_acceptance.lane_c_fixtures(checks, tree, SUITES)
        + w7_acceptance.activation_fixtures(manifest, tree, SUITES)
    )
    return [closed(fixture) for fixture in fixtures]


SUITES = frozenset({
    "test.ravia", "test.runtime", "test.controls", "test.controls.rendering", "test.navigation", "test.richtext", "test.portable", "test.maps", "test.maplibre", "test.macos",
    "test.a2ui", "test.audio", "test.billing", "test.camera", "test.push", "test.rendering", "test.tools", "test.video", "test.webview",
    "test.compiler", "test.language-server", "test.web", "test.three", "test.samples.m10", "test.three.video",
    "test.samples.m2a2", "test.samples.m14", "test.samples.m15", "test.samples.m16", "test.samples.m16.web",
    "test.samples.m7d.web",
    "test.native.geometry", "test.native.frame",
    "test.integration", "test.rust", "test.sqlite",
    "test.native.layout", "test.native.paint", "test.native.images", "test.native.text",
    "test.native.gpu", "test.native.gpu.three", "test.native.software", "test.native.consumers", "test.engine",
})


# What was one suite, Ravia.Tests, until DX3 W2. A private runtime edit still runs all of it.
SPLIT = frozenset({
    "test.ravia", "test.a2ui", "test.audio", "test.billing", "test.camera", "test.push", "test.rendering", "test.controls.rendering", "test.navigation", "test.richtext", "test.tools", "test.video", "test.webview",
})


# The cases of Ravia.Tests that DX3 W2 moved into suites with other tests. A private runtime edit runs exactly these there.
MOVED = {
    "test.macos": (
        "Alpha3GapsTests LaneDM9MacOsExtractionParityTests LaneDW1MobileImeAndBridgeTests "
        "LaneDW2AccessibilityV2AndPredictiveBackTests LaneDW2CoreBridgesTests "
        "LaneDW2MultiWindowAndFileDropTests LaneDW3cBackgroundAndCrashTests LaneDW3cRestorationTests "
        "LaneDW4bNativeViewAdapterTests LaneDW4cSqliteTests LaneDW6aSystemMaterialEdrLowPowerTests "
        "LaneDW7aMacOsBitmapPresenterTests LaneDW7aRendererSelectionAndCpuLoopTests "
        "LaneDW7bLiveStartupAndDialogTests LaneEW7bM14CloseoutTests M4b2bEngineHooksTests "
        "M5b1CursorsAndShortcutsTests M6a1AppBuilderAndBridgeTests M6a1CoverageAndEdgeCasesTests "
        "MacOsBridgeGuardsTests MacRelativePointerTests SurfaceMacRecoveryTests "
        "Wave2BEdgeCaseCoverageTests"),
    "test.maplibre": (
        "M5c2MapLibreComponentTests M5c2NativeEngineUnitTests M5c3aMapLibreTier1ComponentTests "
        "M5c3bMapLibreTier2ComponentTests M5c3cMapLibreTier3ComponentTests"),
    "test.web": (
        "ComponentRuntimeAndCodegenTests LaneCM15ControlPilotsTests LaneEW5aCngAndTemplateTests "
        "WebGpuLayoutDifferentialParityTests"),
    "test.compiler": "Wave9EM16F5IntegrationTests",
    "test.integration": "M6a2SwiftPluginPipelineAndTemplateTests.LiveMacOsSwiftFramework_",
}


# The narrow fixtures from before W3, with the suites on which each of them has no opinion, because they
# run the edited code through the engine although no route names them. Every other suite is forbidden, also one that is added later.
NARROW = {
    "m0-app-only": frozenset(),
    "maps-projection-private": frozenset(),
    "maps-polyline-stress-private": frozenset(),
    "maplibre-fake-provider-private": frozenset(),
    "radiobutton-private-helper": frozenset(),
    "overlay-placement-private": frozenset({"test.portable", "test.macos"}),
    "runtime-hidpi-private": frozenset(),
}


def closed(fixture):
    if fixture.id not in NARROW:
        return fixture
    return replace(
        fixture,
        forbidden_affected_checks=fixture.forbidden_affected_checks
        | (SUITES - fixture.required_affected_checks - NARROW[fixture.id]),
        forbidden_quick_checks=fixture.forbidden_quick_checks | (SUITES - fixture.required_quick_checks))


def swap(old, new):
    """An edit that replaces one piece of text, and fails the fixture when that text has moved."""
    def edit(text):
        if text.count(old) != 1:
            raise ValueError(f"Disposable fixture edit expects {old!r} exactly once")
        return text.replace(old, new)
    return edit


def edited(fixture_id, description, tree, path, change, *, required, siblings, **bounds):
    """A one-file fixture. Every suite that is neither required nor listed elsewhere is forbidden."""
    return AcceptanceFixture(
        id=fixture_id, description=description, paths=(path,),
        edits={path: _apply_disposable_edit(tree, path, change)},
        required_affected_checks=frozenset(required),
        forbidden_affected_checks=(siblings - set(required)) | bounds.pop("also_forbidden", frozenset()), **bounds)


def frame_fixtures(checks, tree):
    """Rendering Contracts: the packet declarations and the private validation behind them (Step 2.2)."""
    if "test.native.frame" not in checks:
        return []
    source = "native/ravia_frame/src/"
    geometry = "native/ravia_geometry/src/lib.rs"
    parity = {"test.rendering": frozenset({"FullyQualifiedName~HeadlessLayoutAndGpuTests"}),
              "test.engine": frozenset({"FullyQualifiedName~EnginePacketAndLayoutTests",
                                        "FullyQualifiedName~RustDeclarationParityTests"})}
    private = {"fmt.rust", "test.native.frame", "rust.lint.default", "rust.coverage.default"}
    quick = {"required_quick_checks": frozenset({"fmt.rust", "test.native.frame"}),
             "forbidden_quick_checks": (SUITES - {"test.native.frame"}) | {"rust.coverage.default"}}
    return [
        edited("frame-validation-private",
               "A private validation edit keeps the managed cases that render packets through it "
               "(HeadlessLayoutAndGpuTests, EnginePacketAndLayoutTests) and the parity cases (RustDeclarationParityTests), and nothing else",
               tree, source + "abi_validate.rs",
               swap("    if node_count > MAX_NODES || utf8_count > UTF8_CAPACITY_BYTES {\n",
                    "    let too_large = node_count > MAX_NODES || utf8_count > UTF8_CAPACITY_BYTES;\n    if too_large {\n"),
               required=private | {"test.rendering", "test.engine"}, siblings=SUITES, required_affected_filters=parity,
               also_forbidden=frozenset({"rust.coverage.three", "rust.coverage.m6b"}), required_scope="private",
               required_integration_extras=frozenset({"rust.coverage.three", "rust.software-optout", "native.modes"}),
               **quick),
        edited("frame-validation-public",
               "A changed signature of the validator widens to every consumer",
               tree, source + "abi_validate.rs",
               swap("pub const fn ranges_overlap_or_wrap(", "pub const fn ranges_overlap("),
               required=private | {"rust.coverage.three", "test.rendering", "test.macos", "test.three"},
               siblings=frozenset({"test.native.geometry"}), required_scope="public_surface"),
        edited("frame-contract",
               "A packet contract edit reaches managed and native producers and consumers",
               tree, source + "abi.rs",
               swap("pub const MAX_NODES: usize = 4096;", "pub const MAX_NODES: usize = 8192;"),
               required=private | {"rust.lint.no-software", "rust.lint.three", "rust.coverage.three", "test.rendering",
                                   "test.runtime", "test.portable", "test.macos", "test.three", "test.web"},
               siblings=frozenset({"test.native.geometry", "rust.lint.m6b", "rust.coverage.m6b", "model.test"}),
               required_scope="contract",
               required_affected_nodes=frozenset({
                   "native/ravia_native/Cargo.toml", "native/ravia_native/Cargo.toml#three",
                   "src/Ravia/Ravia.csproj", "src/Ravia.Gpu/Ravia.Gpu.csproj"}),
               required_integration_extras=frozenset({
                   "aot.M0", "aot.M16", "aot.mobile-android", "aot.mobile-ios", "native.modes", "rust.mobile",
                   "rust.software-optout"})),
        edited("geometry-contract", "The layout box that the engine fills and Ravia reads reaches both sides",
               tree, geometry, swap("    pub content_height: f32,\n", "    pub content_height: f64,\n"),
               required={"fmt.rust", "test.native.geometry", "test.native.frame", "rust.coverage.default",
                         "rust.coverage.three", "test.runtime", "test.controls", "test.portable", "test.rendering", "test.web"},
               siblings=frozenset({"rust.lint.m6b", "rust.coverage.m6b", "test.rust", "model.test"}),
               required_affected_nodes=frozenset({"src/Ravia/Ravia.csproj", "native/ravia_frame/Cargo.toml"}),
               required_scope="contract"),
        edited("frame-tests-only", "An edit inside the crate's own tests runs only that crate",
               tree, source + "tests.rs",
               swap("    //Cycle detection (node 0", "    // Cycle detection (node 0"),
               required=private, siblings=SUITES, also_forbidden=frozenset({"rust.coverage.three"}),
               required_scope="private", **quick),
    ]


def _managed_terms(names):
    return frozenset("FullyQualifiedName~" + name for name in names.split())


def _service_consumers(name):
    """Pin the exact selectors independently of the manifest, including both font paths."""
    common = "tests_layout_parity:: tests_m5a2::m5a2_svg_custom_font_ tests::shared_renderer_context_detach_ "
    if name == "images":
        engine = "EnginePacketAndLayoutTests.EngineConsumer_ImageNaturalDimensionsAndRelease"
        managed = ("ImagePipelineTests LaneAW3AnimatedAndCompressedTests LaneAW4ImagePlaceholderTests "
                   "M5a2CropRotateGradientsSvgOffscreenTests.OffscreenRenderer_ "
                   "M5a2CropRotateGradientsSvgOffscreenTests.SteadyState_ "
                   "M5a2CropRotateGradientsSvgOffscreenTests.M5a2_Primitives_")
        native = ("tests::image_ tests::headless_image_ tests::shared_renderer_image_ tests_m8b::animated_ "
                  "tests_m8b::standalone_image_ tests_m8b::heic_avif_ tests_m8b::ffi_m8b_ "
                  "tests_m5a2::m5a2_svg_blocks_ tests_m5a2::m5a2_svg_resvg_ tests_m5a2::m5a2_headless_gpu_image_ "
                  "tests_m5a2::m5a2_headless_resize_png_ tests_m5a::image_crossfade_ tests_software::software_image_ "
                  "tests_software_w7b::w7b_post_shrink_image_")
    else:
        engine = "EnginePacketAndLayoutTests.EngineConsumer_HeadlessLayoutSteadyState"
        managed = ("LaneAW1FontFallbackTests M5a1TypographyRichTextSelectionTests LaneAW2BidiRtlBordersTests "
                   "M6a2RichTextTests M4b1GridAndIconTests.IconPrimitive_")
        native = ("tests::layout_compute_and_atlas_ tests::shared_renderer_glyph_ tests::multi_renderer_sync_ "
                  "tests_font_fallback:: tests::m2a_caret_ "
                  "tests_m5a::m5a1_custom_font_ "
                  "tests_m5a::m5a1_headless_gpu_ "
                  "tests_m5a::m5a1_review_ tests_m5a::narrow_flex_ tests_m5a::font_replacement_ "
                  "tests_m4b::multiline_text_ tests_m7a2::bidi_ tests_m7a2::ffi_m7a_bidi_ tests_m7a2::m7a2_review_ "
                  "tests_software::software_text_ tests_software::software_mid_frame_glyph_")
    return {"test.native.consumers": frozenset((common + native).split()),
            "test.engine": _managed_terms(engine), "test.rendering": _managed_terms(managed)}


def service_fixtures(checks, tree):
    """Private service calculations get the owning unit suite and filtered engine consumers."""
    out = []
    for name, file, old, new in (
        ("images", "dimensions.rs", "if scale >= 1.0", "if scale > 1.0"),
        ("text", "physical_metrics.rs", "font_weight.clamp(100, 900)", "font_weight.clamp(100, 800)"),
    ):
        suite = "test.native." + name
        if suite not in checks:
            continue
        extra_suites = {"test.samples.m2a2"} if name == "images" else {"test.tools"}
        filters = dict(_service_consumers(name))
        if name == "images":
            filters["test.samples.m2a2"] = _managed_terms("LaneAW4ImagePlaceholderTests")
        else:
            filters["test.tools"] = _managed_terms("M5a1TypographyRichTextSelectionTests")
        out.append(edited(
            f"{name}-calculation-private", f"Private {name} arithmetic must not test sibling packages",
            tree, f"native/ravia_{name}/src/{file}", swap(old, new),
            required={"fmt.rust", suite, "test.native.consumers", "test.engine", "test.rendering"} | extra_suites,
            siblings=SUITES, required_scope="private",
            also_forbidden={"rust.coverage.default", "rust.coverage.three", "rust.coverage.m6b"},
            required_affected_filters=filters,
            require_unfiltered_quick=frozenset({suite}), require_whole_affected=frozenset({suite}),
            required_quick_checks=frozenset({"fmt.rust", suite}),
            forbidden_quick_checks=(SUITES - {suite}) | {"rust.coverage.default", "rust.coverage.three"},
            required_integration_extras=frozenset({"rust.coverage.default", "rust.coverage.three", "native.modes"}),
        ))
    if "android.consumers" in checks:
        focused = _managed_terms("AndroidVideoFrameRulesTests")
        consumers = {
            "test.video": focused | _managed_terms("AndroidVideoRegistrationTests"),
            "test.tools": focused | _managed_terms(
                "AndroidListenerLifetimeTests.VideoImageListener_IsNeverDisposed "
                "LaneDW3cRaviaViewAndZeroGcTests.PackageBoundaries_ LaneDW4bNativeViewAdapterTests.MF7_"),
            "test.macos": _managed_terms("LaneDW4bNativeViewAdapterTests.MF8_"),
            "test.rendering": _managed_terms(
                "VideoAndNativeHostTests.AndroidInherit_ VideoAndNativeHostTests.FrameLoopController_DedicatedCachedVideoRedraw_ "
                "VideoAndNativeHostTests.VideoAndNativeHost_ValueTypes_ VideoAndNativeHostTests.Headless_VideoNv12AndP010_ "
                "VideoZeroGcTests")}
        out.append(edited(
            "android-video-private", "Frame handling selects Android without Apple playback or Core unit tests",
            tree, "src/Ravia.Video.Android/AndroidVideoFrameRules.cs", swap("if (!inspected)", "if (inspected == false)"),
            required={"fmt.managed", "test.video", "test.tools", "test.macos", "test.rendering", "build.strict"},
            siblings=SUITES, required_scope="private",
            required_quick_checks=frozenset({"fmt.managed", "test.video"}),
            forbidden_quick_checks=SUITES - {"test.video"},
            required_affected_filters=consumers,
            required_quick_filters={"test.video": focused},
            required_integration_extras=frozenset({"android.consumers", "aot.mobile-android", "package.verify"}),
        ))
    return out


def layout_fixtures(checks, tree):
    """Independent layout solver crate and ExtTextRequest/metrics contracts (Steps 2.3 and 2.4)."""
    if "test.native.layout" not in checks:
        return []
    source = "native/ravia_layout/src/"
    private = {"fmt.rust", "test.native.layout", "rust.lint.default", "rust.coverage.default"}
    quick = {"required_quick_checks": frozenset({"fmt.rust", "test.native.layout"}),
             "forbidden_quick_checks": (SUITES - {"test.native.layout"}) | {"rust.coverage.default"}}
    note = lambda text: text + "\n// Disposable layout fixture edit.\n"
    ravia_layout_filters = frozenset({
        "FullyQualifiedName~HeadlessLayoutAndGpuTests",
        "FullyQualifiedName~LaneAW2BidiRtlBordersTests",
        "FullyQualifiedName~OverlayPortalTests",
        "FullyQualifiedName~M4b2aOverlaysAndSheetTests",
        "FullyQualifiedName~FlipLayoutMotionTests",
        "FullyQualifiedName~ScrollViewTests",
        "FullyQualifiedName~M4b1GridAndIconTests",
        "FullyQualifiedName~M5a1TypographyRichTextSelectionTests",
        "FullyQualifiedName~M6a2RichTextTests",
        "FullyQualifiedName~LaneDW3aOverlayTests",
        "FullyQualifiedName~HitTestingAndFocusTests",
    })
    out = [
        edited("layout-solver-private",
               "Private layout direction edit runs ravia_layout in quick without wgpu, and ravia_layout, default coverage and filtered layout consumers in affected",
               tree, source + "direction.rs", note,
               required=private | {"test.rendering", "test.tools", "test.integration"} | ({"test.engine"} if "test.engine" in checks else set()),
               siblings=SUITES - {"test.rendering", "test.tools", "test.integration"},
               required_affected_filters={
                   "test.rendering": ravia_layout_filters,
                   "test.tools": frozenset({"FullyQualifiedName~M5a1TypographyRichTextSelectionTests"}),
                   "test.integration": frozenset({"FullyQualifiedName~LaneAW2BidiRtlBordersTests"}),
                   **({"test.engine": frozenset({"FullyQualifiedName~EnginePacketAndLayoutTests"})} if "test.engine" in checks else {}),
               },
               also_forbidden=frozenset({"rust.coverage.three", "rust.coverage.m6b"}),
               required_scope="private",
               required_integration_extras=frozenset({"rust.coverage.three", "rust.software-optout", "native.modes"}),
               **quick),
        edited("layout-direction-public",
               "Renaming a public solver helper signature widens to engine coverage and consumers",
               tree, source + "direction.rs",
               swap("pub fn compute_node_effective_rtl(", "pub fn compute_effective_rtl("),
               required=private | {"rust.coverage.three", "test.rendering",
                                   *(("test.engine",) if "test.engine" in checks else ())},
               siblings=frozenset({"test.native.geometry", "test.native.frame"}),
               required_scope="public_surface"),
        edited("layout-metrics-contract",
               "Layout metrics trait contract edit widens to layout, engine coverage, and managed engine consumers",
               tree, source + "metrics.rs", note,
               required=private | {"rust.lint.no-software", "rust.lint.three", "rust.coverage.three", "test.rendering",
                                   *(("test.engine",) if "test.engine" in checks else ())},
               siblings=frozenset({"test.native.geometry", "test.native.frame", "rust.lint.m6b", "rust.coverage.m6b", "model.test"}),
               required_scope="contract"),
    ]
    text_req = "native/ravia_frame/src/text_request.rs"
    if text_req in tree.files:
        out.append(edited(
            "frame-text-request-contract",
            "ExtTextRequest contract edit in ravia_frame widens to frame, layout, engine coverage, and managed engine consumers",
            tree, text_req, note,
            required={"fmt.rust", "test.native.frame", "test.native.layout", "rust.lint.default",
                      "rust.lint.no-software", "rust.lint.three", "rust.coverage.default", "rust.coverage.three",
                      "test.rendering", *(("test.engine",) if "test.engine" in checks else ())},
            siblings=frozenset({"test.native.geometry", "rust.lint.m6b", "rust.coverage.m6b", "model.test"}),
            required_scope="contract",
        ))
    return out


def suite_fixtures(checks, tree):
    """The suites that left Ravia.Tests in Step 1.3: integration, Rust bindings and SQLite."""
    if not {"test.integration", "test.rust", "test.sqlite"} <= checks.keys():
        return []
    engine = frozenset({"rust.coverage.default", "rust.coverage.three"})
    m4b = frozenset(f"FullyQualifiedName~{name}" for name in (
        "LaneCW1TextAndErrorBoundaryTests", "LaneCW2PickersAndShowcaseTests", "LaneCW3aTreeDrawerMenuTests",
        "LaneCW3bZeroGcAndLintTests", "LaneCW4NavLinkAndUniversalLinksTests", "LaneCW6aFxControlsAndLightSceneTests"))
    reader = frozenset({"FullyQualifiedName~M4eRaviaLibTemplateTests"})  # It reads the source files of the same app.
    binding, crate = "src/Ravia.Rust/RustCallbackRegistry.cs", "samples/Ravia.Samples.M6b/rust/src/lib.rs"

    def quick(*names):
        return {"required_quick_checks": frozenset(names), "forbidden_quick_checks": SUITES - set(names)}

    def note(text):
        return text + "\n// Disposable fixture edit.\n"
    return [
        edited("sqlite-generator-private",
               "A private generator edit runs the SQLite suite and the one app case that renders generated rows",
               tree, "src/Ravia.Sqlite.Generators/SqliteRowGenerator.cs", swap(
                   "TypeDeclarationSyntax decl)\n    {\n        for (int i = 0; i < decl.Modifiers.Count; i++)\n        {\n"
                   "            if (decl.Modifiers[i].IsKind(SyntaxKind.PartialKeyword))",
                   "TypeDeclarationSyntax decl)\n    {\n        for (int i = 0; i < decl.Modifiers.Count; i++)\n        {\n"
                   "            SyntaxToken one = decl.Modifiers[i];\n            if (one.IsKind(SyntaxKind.PartialKeyword))"),
               required={"fmt.managed", "test.sqlite", "test.macos"}, siblings=SUITES, also_forbidden=engine,
               required_affected_filters={"test.macos": frozenset({"FullyQualifiedName~LaneDW4cSqliteTests"})},
               required_integration_extras=frozenset({"package.pack", "package.verify"}), required_scope="private",
               **quick("fmt.managed", "test.sqlite")),
        edited("rust-binding-private",
               "A private edit of the Rust binding runtime runs its suite and the cases that load Swift libraries with it",
               tree, binding, swap(
                   "int candidate = (_scanCursor + offset) % length;",
                   "int next = _scanCursor + offset;\n                int candidate = next % length;"),
                required={"fmt.managed", "test.rust", "test.tools", "test.integration"}, siblings=SUITES,
                also_forbidden=engine | {"rust.coverage.m6b"},
                required_affected_filters={
                    "test.tools": frozenset({"FullyQualifiedName~LaneBW5NativeModuleRuntimeTests"}),
                    "test.integration": frozenset({
                        "FullyQualifiedName~M6a2SwiftPluginPipelineAndTemplateTests."
                        "LiveMacOsSwiftFramework_BuildsViaScriptAndStreamsZeroGcCallbacks"})},
               required_integration_extras=frozenset({"aot.M6b", "package.pack", "package.verify"}),
               required_scope="private", **quick("fmt.managed", "test.rust")),
        edited("bindgen-fixture-crate", "The M6b crate reaches the suite that calls its bindings, never Ravia.Tests",
               tree, crate, note,
               required={"fmt.m6b", "rust.lint.m6b", "rust.coverage.m6b", "test.rust"}, siblings=SUITES,
               also_forbidden=engine, required_integration_extras=frozenset({"aot.M6b"})),
        edited("sample-as-fixture", "An app that tests load runs exactly the cases that load it",
               tree, "samples/Ravia.Samples.M4b/M4bDemoRoutes.cs", note,
               required={"fmt.managed", "test.integration", "test.tools"}, siblings=SUITES, also_forbidden=engine,
               required_affected_filters={"test.integration": m4b, "test.tools": reader},
               required_integration_extras=frozenset({"aot.M4b"}),
               required_quick_filters={"test.integration": m4b}, **quick("fmt.managed", "test.integration")),
        edited("integration-only", "An edit of one integration class runs that suite, and only that class in quick",
               tree, "tests/Ravia.Integration.Tests/M4d2CliAndTemplatesTests.cs", note,
               required={"fmt.managed", "test.integration"}, siblings=SUITES, also_forbidden=engine,
               required_quick_filters={"test.integration": frozenset({"FullyQualifiedName~M4d2CliAndTemplatesTests"})},
               **quick("fmt.managed", "test.integration")),
    ]


def sample_selector_fixtures(checks, tree):
    """Step 1.6 sample selector isolation: M2a vs M2a2 remain strictly distinct."""
    out = []
    m2a, m2a2 = "samples/Ravia.Samples.M2a/Program.cs", "samples/Ravia.Samples.M2a2/Program.cs"
    if m2a in tree.files and "aot.M2a" in checks:
        out.append(AcceptanceFixture(
            id="m2a-distinct-from-m2a2",
            description="Editing M2a selects its integration fixture test and aot.M2a without pulling in M2a2",
            paths=(m2a,),
            required_affected_checks=frozenset({"fmt.managed", "test.integration"}),
            required_affected_filters={"test.integration": frozenset({"FullyQualifiedName~LaneAW2BidiRtlBordersTests"})},
            forbidden_affected_checks=SUITES - {"test.integration"},
            required_affected_nodes=frozenset({"samples/Ravia.Samples.M2a/Ravia.Samples.M2a.csproj"}),
            forbidden_affected_nodes=frozenset({"samples/Ravia.Samples.M2a2/Ravia.Samples.M2a2.csproj"}),
            required_integration_extras=frozenset({"aot.M2a"}),
        ))
    if m2a2 in tree.files and "aot.M2a2" in checks:
        out.append(AcceptanceFixture(
            id="m2a2-distinct-from-m2a",
            description="Editing M2a2 selects M2a2 consumers and aot.M2a2 without pulling in M2a or test.integration",
            paths=(m2a2,),
            required_affected_checks=frozenset({"fmt.managed", "test.samples.m2a2"}),
            forbidden_affected_checks=SUITES - {"test.samples.m2a2"},
            required_affected_nodes=frozenset({"samples/Ravia.Samples.M2a2/Ravia.Samples.M2a2.csproj"}),
            forbidden_affected_nodes=frozenset({"samples/Ravia.Samples.M2a/Ravia.Samples.M2a.csproj"}),
            required_integration_extras=frozenset({"aot.M2a2"}),
        ))
    return out


def web_map_fixtures(checks, tree):
    """Step 3.4 Web map adapter private route (forbids Maps/MapLibre/Ravia/native suites)."""
    reg = "src/Ravia.MapLibre.Web/WebMapsAdapterRegistry.cs"
    if reg not in tree.files or "test.web" not in checks:
        return []
    quick_terms = _managed_terms(
        "LaneDW5bMapLibreAndMapsTests LaneEW5bWebRegressionTests "
        "MapLibreWebGpuLayoutTests Step34MapsWebBoundaryTests"
    )
    consumer_terms = _managed_terms("LaneDW5bTrimZeroGcAndJsHygieneTests Wave5CWebMediaCoverageTests")
    return [
        edited(
            "web-map-adapter-private",
            "Private Ravia.MapLibre.Web edit selects only filtered test.web and test.samples.m7d.web, and forbids desktop/native/Maps suites",
            tree, reg, lambda s: s + "\n// Disposable Step 3.4 private adapter note.\n",
            required={"fmt.managed", "build.strict", "test.web", "test.samples.m7d.web"},
            siblings=SUITES,
            also_forbidden=frozenset({"rust.coverage.default", "rust.coverage.three", "rust.coverage.m6b"}),
            required_scope="private",
            required_affected_filters={"test.web": quick_terms | consumer_terms,
                                       "test.samples.m7d.web": _managed_terms("LaneDW5bTrimZeroGcAndJsHygieneTests")},
            required_quick_checks=frozenset({"fmt.managed", "test.web"}),
            forbidden_quick_checks=(SUITES - {"test.web"}) | {"rust.coverage.default", "rust.coverage.three"},
            required_quick_filters={"test.web": quick_terms},
            required_integration_extras=frozenset({"web.e2e", "web.parity", "package.verify"}),
        ),
    ]


def evaluate_fixture(fixture, plan, quick_choice=None, executed_evidence=None):
    """Evaluate one AcceptanceFixture against planner, quick choice, and optional execution evidence."""
    problems = []
    prefix = f"[{fixture.id}]"

    if plan["mode"] == "full" and fixture.expected_mode != "full":
        problems.append(
            f"{prefix} Explicit full fallback cannot pass an independence fixture "
            f"(escalations: {[e['reason'] for e in plan['escalations']]})"
        )
        return problems
    if plan["mode"] != fixture.expected_mode:
        problems.append(f"{prefix} Expected mode {fixture.expected_mode!r}, got {plan['mode']!r}")

    affected_checks = {c["check"] for c in plan["checks"]}
    affected_nodes = {a["node"] for a in plan["affected"]}
    extras = {c["check"] for c in plan["integration_extras"]}

    missing_checks = sorted(fixture.required_affected_checks - affected_checks)
    if missing_checks:
        problems.append(f"{prefix} Missing required affected check(s): {missing_checks}")
    extra_checks = sorted(fixture.forbidden_affected_checks & affected_checks)
    if extra_checks:
        problems.append(f"{prefix} Unjustified extra affected suite(s): {extra_checks}")

    missing_nodes = sorted(fixture.required_affected_nodes - affected_nodes)
    if missing_nodes:
        problems.append(f"{prefix} Missed affected consumer node(s): {missing_nodes}")
    extra_nodes = sorted(fixture.forbidden_affected_nodes & affected_nodes)
    if extra_nodes:
        problems.append(f"{prefix} Unchanged prerequisite leaked into affected nodes: {extra_nodes}")

    missing_extras = sorted(fixture.required_integration_extras - extras)
    if missing_extras:
        problems.append(f"{prefix} Missing deferred integration extra(s): {missing_extras}")
    extra_forb = sorted(fixture.forbidden_integration_extras & extras)
    if extra_forb:
        problems.append(f"{prefix} Unjustified deferred integration extra(s): {extra_forb}")

    if fixture.require_public_surface_widening:
        classifications = plan.get("edit_classifications", {})
        if not any(classifications.get(p, {}).get("scope") == "public_surface" for p in fixture.paths):
            problems.append(
                f"{prefix} Expected public_surface classification for {list(fixture.paths)}, "
                f"got { {p: classifications.get(p, {}).get('scope') for p in fixture.paths} }"
            )

    if fixture.required_scope:
        scopes = {p: plan.get("edit_classifications", {}).get(p, {}).get("scope") for p in fixture.paths}
        if set(scopes.values()) != {fixture.required_scope}:
            problems.append(f"{prefix} Expected scope {fixture.required_scope!r}, got {scopes}")

    for item in plan["checks"]:
        if item["check"] in fixture.require_whole_affected and item["filter"]:
            problems.append(f"{prefix} Affected suite {item['check']} must run whole, but is filtered: {item['filter']}")
        if item["check"] in fixture.required_affected_filters:
            found = set((item["filter"] or "").split("|")) - {""}
            wanted = fixture.required_affected_filters[item["check"]]
            if not found or not any(tok == "--filter" or tok.startswith("FILTER=") for tok in item["command"]):
                problems.append(f"{prefix} Affected suite {item['check']} silently widened to the entire assembly")
            elif found != wanted:
                problems.append(f"{prefix} Affected filter for {item['check']} is {sorted(found)}, "
                                f"expected {sorted(wanted)}")

    if quick_choice is not None:
        quick_by_check = {item["check"]: item for item in quick_choice.chosen.values()}
        quick_ids = set(quick_by_check)
        missing_q = sorted(fixture.required_quick_checks - quick_ids)
        if missing_q:
            problems.append(f"{prefix} Missing required quick check(s): {missing_q}")
        extra_q = sorted(fixture.forbidden_quick_checks & quick_ids)
        if extra_q:
            problems.append(f"{prefix} Unjustified extra quick suite(s): {extra_q}")

        for ck, req_terms in sorted(fixture.required_quick_filters.items()):
            item = quick_by_check.get(ck)
            if item is None:
                continue
            flt = item.get("filter")
            cmd = item.get("command", [])
            has_cli_filter = any(tok == "--filter" or tok.startswith("FILTER=") for tok in cmd)
            if not flt or not has_cli_filter:
                problems.append(
                    f"{prefix} Filter for {ck} silently widened to entire assembly "
                    f"(filter={flt!r}, command={cmd})"
                )
                continue
            terms = set(flt.split("|"))
            missing_terms = sorted(req_terms - terms)
            if missing_terms:
                problems.append(f"{prefix} Quick filter for {ck} missing required term(s): {missing_terms}")

        for ck, forb_terms in sorted(fixture.forbidden_quick_filters.items()):
            item = quick_by_check.get(ck)
            if item is None or not item.get("filter"):
                continue
            terms = set(item["filter"].split("|"))
            hit_forb = sorted(forb_terms & terms)
            if hit_forb:
                problems.append(f"{prefix} Quick filter for {ck} included forbidden term(s): {hit_forb}")

        for ck in sorted(fixture.require_unfiltered_quick):
            item = quick_by_check.get(ck)
            if item is not None and item.get("filter"):
                problems.append(
                    f"{prefix} Expected {ck} to widen unfiltered in quick, but remained filtered: {item['filter']}"
                )

    if executed_evidence:
        for ck, evidence in sorted(executed_evidence.items()):
            item = ({i["check"]: i for i in quick_choice.chosen.values()}.get(ck)
                    if quick_choice is not None else None)
            expected_filter = item.get("filter") if item else None
            if expected_filter:
                for p in results.check_executed_filter_bounds(
                    evidence,
                    expected_filter=expected_filter,
                    required_cases=fixture.required_quick_filters.get(ck, ()),
                    forbidden_cases=fixture.forbidden_quick_filters.get(ck, ()),
                ):
                    problems.append(f"{prefix} {ck}: {p}")

    return problems
