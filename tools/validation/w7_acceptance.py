"""DX2 Wave 7 (Activation V1) acceptance fixtures for shared/global, mixed, and SQLite runtime routes."""

from acceptance import AcceptanceFixture, _apply_disposable_edit, edited


def activation_fixtures(manifest, tree, all_suites):
    """Frozen required/forbidden bounds for V1 edge-input routes and SQLite runtime."""
    checks = manifest["checks"]
    full_extras = frozenset(manifest.get("full_integration", ()))
    out = []

    # 1. Shared / global inputs must escalate to mode=full with ci.full + all full_integration extras.
    if "Directory.Build.props" in tree.files:
        out.append(AcceptanceFixture(
            id="shared-global-build-props",
            description="Editing Directory.Build.props escalates to full CI and all full_integration extras",
            paths=("Directory.Build.props",),
            expected_mode="full",
            required_affected_checks=frozenset({"ci.full"}),
            required_integration_extras=full_extras,
        ))

    if "Makefile" in tree.files:
        out.append(AcceptanceFixture(
            id="shared-global-makefile",
            description="Editing Makefile escalates to full CI and all full_integration extras (incl. validation.selftest)",
            paths=("Makefile",),
            expected_mode="full",
            required_affected_checks=frozenset({"ci.full"}),
            required_integration_extras=full_extras,
        ))

    # 2. Mixed multi-owner private edit: exact union of Maps projection + Geometry overlay without third-party suites.
    wmp = "src/Ravia.Maps/WebMercatorProjection.cs"
    overlay_rs = "native/ravia_geometry/src/overlay.rs"
    if wmp in tree.files and overlay_rs in tree.files and {"test.maps", "test.native.geometry"} <= checks.keys():
        wmp_priv = _apply_disposable_edit(
            tree, wmp,
            lambda s: s.replace(
                "double wrapped = ((longitude + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;\n"
                "        return wrapped == 180.0 ? -180.0 : wrapped;",
                "double wrappedLon = ((longitude + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;\n"
                "        return wrappedLon == 180.0 ? -180.0 : wrappedLon;",
            ),
        )
        overlay_priv = _apply_disposable_edit(
            tree, overlay_rs,
            lambda s: s + "\n// Disposable W7 mixed private overlay note.\n",
        )
        mixed_req = frozenset({
            "fmt.managed", "fmt.rust", "test.maps", "test.maplibre", "test.web",
            "test.native.geometry", "rust.coverage.default", "test.rendering",
        })
        out.append(AcceptanceFixture(
            id="mixed-private-maps-geometry",
            description="Mixed private Maps projection + Geometry overlay takes exact union without third-party suites",
            paths=(wmp, overlay_rs),
            edits={wmp: wmp_priv, overlay_rs: overlay_priv},
            required_affected_checks=mixed_req,
            required_affected_filters={
                "test.rendering": frozenset({"FullyQualifiedName~OverlayPortalTests"}),
                "test.web": frozenset({
                    "FullyQualifiedName~LaneDW5bMapLibreAndMapsTests",
                    "FullyQualifiedName~Step34MapsWebBoundaryTests",
                    "FullyQualifiedName~Wave5CWebMediaCoverageTests",
                }),
            },
            forbidden_affected_checks=(all_suites - mixed_req) | frozenset({
                "rust.coverage.three", "rust.coverage.m6b", "model.test",
            }),
            required_quick_checks=frozenset({"fmt.managed", "fmt.rust", "test.maps", "test.native.geometry"}),
            forbidden_quick_checks=(all_suites - {"test.maps", "test.native.geometry"}) | {
                "rust.coverage.default", "rust.coverage.three",
            },
            required_quick_filters={
                "test.maps": frozenset({"FullyQualifiedName~M5c1MapsProjectionGpxTests.WebMercator"}),
                "test.native.geometry": frozenset({"overlay"}),
            },
            forbidden_quick_filters={
                "test.maps": frozenset({"FullyQualifiedName~M5c1MapsProjectionGpxTests.PolylineSimplifier"}),
            },
            required_integration_extras=frozenset({
                "aot.M5c2", "web.parity", "rust.coverage.three", "rust.software-optout", "native.modes",
            }),
            required_scope="private",
        ))

    # 3. Mixed private + global edit must escalate to mode=full.
    if wmp in tree.files and "Directory.Build.props" in tree.files:
        wmp_priv = _apply_disposable_edit(
            tree, wmp,
            lambda s: s + "\n// Disposable W7 mixed private + global note.\n",
        )
        out.append(AcceptanceFixture(
            id="mixed-private-plus-global",
            description="Mixing a private Maps edit with Directory.Build.props escalates to mode=full",
            paths=(wmp, "Directory.Build.props"),
            edits={wmp: wmp_priv},
            expected_mode="full",
            required_affected_checks=frozenset({"ci.full"}),
            required_integration_extras=full_extras,
        ))

    # 4. Private src/Ravia.Sqlite runtime edit complements sqlite-generator-private.
    sqlite_rt = "src/Ravia.Sqlite/SqliteDatabase.cs"
    if sqlite_rt in tree.files and "test.sqlite" in checks:
        out.append(edited(
            "sqlite-runtime-private",
            "Private src/Ravia.Sqlite runtime edit runs test.sqlite in quick and adds LaneDW4cSqliteTests in affected",
            tree, sqlite_rt,
            lambda s: s + "\n// Disposable W7 private SQLite runtime note.\n",
            required={"fmt.managed", "test.sqlite", "test.macos"},
            siblings=all_suites,
            also_forbidden=frozenset({"rust.coverage.default", "rust.coverage.three", "rust.coverage.m6b"}),
            required_affected_filters={"test.macos": frozenset({"FullyQualifiedName~LaneDW4cSqliteTests"})},
            required_integration_extras=frozenset({"docs.build", "package.pack", "package.verify"}),
            required_scope="private",
            required_quick_checks=frozenset({"fmt.managed", "test.sqlite"}),
            forbidden_quick_checks=(all_suites - {"test.sqlite"}) | {"rust.coverage.default", "rust.coverage.three"},
        ))

    return out
