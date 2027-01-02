"""DX3 W4 Lane C acceptance fixtures for Maps vs MapLibre isolation and Billing/WebView/Push routes."""

from acceptance import _managed_terms, edited


def _note(text):
    return text + "\n// Disposable W4 Lane C private note.\n"


def lane_c_fixtures(checks, tree, all_suites):
    """Frozen required/forbidden bounds for W4 Lane C feature isolation routes."""
    out = []

    def quick(*names):
        return {"required_quick_checks": frozenset(names), "forbidden_quick_checks": all_suites - set(names)}

    if "src/Ravia.Maps/Tiles/MemoryMapTileCache.cs" in tree.files and "test.maps" in checks:
        out.append(edited(
            "maps-tiles-private",
            "Private Maps tile cache edit excludes MapLibre and unrelated suites",
            tree, "src/Ravia.Maps/Tiles/MemoryMapTileCache.cs", _note,
            required={"fmt.managed", "test.maps", "test.rendering", "test.samples.m14"},
            siblings=all_suites,
            required_scope="private",
            required_affected_filters={
                "test.rendering": _managed_terms("Alpha3GapsG20G21Tests M5c1MapsProjectionGpxTests M5c1MapsRenderingTests"),
                "test.samples.m14": _managed_terms("LaneDW7bServiceFallbackTests"),
            },
            required_quick_filters={"test.maps": _managed_terms(
                "M5c1MapsProjectionGpxTests.MapController_AndTileSources M5c1MapsProjectionGpxTests.TileCacheAndHttpSource"
            )},
            **quick("fmt.managed", "test.maps"),
        ))

    if "src/Ravia.Maps/Components/MapView.cs" in tree.files and "test.maps" in checks:
        out.append(edited(
            "maps-component-private",
            "Private MapView edit stays within Maps and Maps-only rendering/web/M14 consumers without MapLibre",
            tree, "src/Ravia.Maps/Components/MapView.cs", _note,
            required={"fmt.managed", "test.maps", "test.rendering", "test.samples.m14", "test.web", "test.samples.m7d.web"},
            siblings=all_suites,
            required_scope="private",
            required_affected_filters={
                "test.rendering": _managed_terms("Alpha3GapsG20G21Tests M5c1MapsRenderingTests"),
                "test.samples.m14": _managed_terms("LaneDW7bServiceFallbackTests"),
                "test.web": _managed_terms("LaneDW5bMapLibreAndMapsTests LaneEW5bWebRegressionTests Step34MapsWebBoundaryTests Wave5BShowcaseAndCoverageTests Wave5CWebMediaCoverageTests"),
                "test.samples.m7d.web": _managed_terms("LaneBW3WebHostTests Wave5BShowcaseAndCoverageTests"),
            },
            **quick("fmt.managed", "test.maps"),
        ))

    if "src/Ravia.Maps/MapController.cs" in tree.files and "test.maps" in checks:
        out.append(edited(
            "maps-controller-private",
            "Private MapController edit retains M7d.Web SyncMapCount host test alongside Maps consumers without MapLibre",
            tree, "src/Ravia.Maps/MapController.cs", _note,
            required={"fmt.managed", "test.maps", "test.rendering", "test.samples.m14", "test.web", "test.samples.m7d.web"},
            siblings=all_suites,
            required_scope="private",
            required_affected_filters={
                "test.rendering": _managed_terms("Alpha3GapsG20G21Tests M5c1MapsRenderingTests"),
                "test.samples.m14": _managed_terms("LaneDW7bServiceFallbackTests"),
                "test.samples.m7d.web": _managed_terms("LaneBW3WebHostTests Wave5BShowcaseAndCoverageTests"),
            },
            **quick("fmt.managed", "test.maps"),
        ))

    if "src/Ravia.MapLibre/Components/MapLibreView.cs" in tree.files and "test.maplibre" in checks:
        out.append(edited(
            "maplibre-view-private",
            "Private MapLibreView edit retains M7d.Web zero-allocation showcase alongside MapLibre rendering and Web consumers",
            tree, "src/Ravia.MapLibre/Components/MapLibreView.cs", _note,
            required={"fmt.managed", "test.maplibre", "test.rendering", "test.web", "test.samples.m7d.web"},
            siblings=all_suites,
            required_scope="private",
            required_affected_filters={
                "test.samples.m7d.web": _managed_terms("LaneDW5bTrimZeroGcAndJsHygieneTests"),
            },
            required_integration_extras=frozenset({"aot.M5c2", "web.parity"}),
            **quick("fmt.managed", "test.maplibre"),
        ))

    if "src/Ravia.MapLibre/Native/MapLibreNativeCallbacks.cs" in tree.files and "test.maplibre" in checks:
        out.append(edited(
            "maplibre-native-private",
            "Private MapLibre native callback edit selects MapLibre unit + native rendering consumers without 2D Maps",
            tree, "src/Ravia.MapLibre/Native/MapLibreNativeCallbacks.cs", _note,
            required={"fmt.managed", "test.maplibre", "test.rendering"},
            siblings=all_suites,
            required_scope="private",
            required_affected_filters={
                "test.rendering": _managed_terms("M5c2MapLibreLiveTests M5c2NativeEngineUnitTests M5c2ViewportExternalTests"),
            },
            required_integration_extras=frozenset({"aot.M5c2", "web.parity"}),
            **quick("fmt.managed", "test.maplibre"),
        ))

    if "src/Ravia.Billing/BillingPolicies.cs" in tree.files and "test.billing" in checks:
        out.append(edited(
            "billing-portable-private",
            "Private Billing policy edit runs only test.billing and forbids sibling plugins, GPU, and general suites",
            tree, "src/Ravia.Billing/BillingPolicies.cs", _note,
            required={"fmt.managed", "test.billing"},
            siblings=all_suites,
            required_scope="private",
            required_quick_filters={"test.billing": _managed_terms("LaneDW3bBillingTests")},
            required_integration_extras=frozenset({"package.pack-optional"}),
            **quick("fmt.managed", "test.billing"),
        ))

    if "src/Ravia.Billing.Android/AndroidBillingService.cs" in tree.files and "android.lean-billing" in checks:
        out.append(edited(
            "billing-android-private",
            "Private Billing Android edit runs JNI/SDK audit and Core+Billing lean probe without Video/Host.Android/iOS",
            tree, "src/Ravia.Billing.Android/AndroidBillingService.cs", _note,
            required={"fmt.managed", "build.strict", "test.tools"},
            siblings=all_suites,
            required_scope="private",
            required_affected_filters={"test.tools": _managed_terms("LaneDW3bBoundaryAbiAndZeroGcTests")},
            required_integration_extras=frozenset({
                "android.lean-billing", "android.adapter-consumers", "aot.mobile-android", "package.pack-optional",
            }),
            forbidden_integration_extras=frozenset({
                "android.consumers", "android.lean-webview", "android.lean-push", "aot.mobile-ios", "build.ios",
            }),
            **quick("fmt.managed", "test.tools"),
        ))

    if "src/Ravia.WebView/WebViewNavigationPolicy.cs" in tree.files and "test.webview" in checks:
        out.append(edited(
            "webview-policy-private",
            "Private WebView policy edit runs ManagedOnly test.webview in quick and WebView-only Ravia.Tests cases in affected",
            tree, "src/Ravia.WebView/WebViewNavigationPolicy.cs", _note,
            required={"fmt.managed", "test.webview", "test.ravia"},
            siblings=all_suites,
            required_scope="private",
            required_affected_filters={"test.ravia": _managed_terms(
                "LaneDW3aBoundaryAbiAndZeroGcTests LaneDW3aReviewRound1Tests LaneDW3aWebViewTests LaneDW4aWebViewAssetsAndRpcTests"
            )},
            required_quick_filters={"test.webview": _managed_terms("LaneDW3aWebViewTests LaneDW4aWebViewAssetsAndRpcTests")},
            required_integration_extras=frozenset({"package.pack-optional"}),
            **quick("fmt.managed", "test.webview"),
        ))

    if "src/Ravia.WebView.Android/AndroidWebViewClients.cs" in tree.files and "android.lean-webview" in checks:
        out.append(edited(
            "webview-android-private",
            "Private WebView Android edit runs WebView/Tools audits and Core+WebView lean probe without Video/Host.Android/iOS",
            tree, "src/Ravia.WebView.Android/AndroidWebViewClients.cs", _note,
            required={"fmt.managed", "build.strict", "test.webview", "test.tools"},
            siblings=all_suites,
            required_scope="private",
            required_affected_filters={
                "test.webview": _managed_terms("LaneDW4aWebViewAssetsAndRpcTests"),
                "test.tools": _managed_terms("LaneDW3aReviewRound1Tests LaneDW3aReviewRound2Tests"),
            },
            required_quick_filters={"test.webview": _managed_terms("LaneDW4aWebViewAssetsAndRpcTests")},
            required_integration_extras=frozenset({
                "android.lean-webview", "android.adapter-consumers", "aot.mobile-android", "package.pack-optional",
            }),
            forbidden_integration_extras=frozenset({
                "android.consumers", "android.lean-billing", "android.lean-push", "aot.mobile-ios", "build.ios",
            }),
            **quick("fmt.managed", "test.webview"),
        ))

    if "src/Ravia.PushNotifications/PushNotificationPolicies.cs" in tree.files and "test.push" in checks:
        out.append(edited(
            "push-portable-private",
            "Private Push policy edit runs ManagedOnly test.push in quick and 1 combined zero-GC case in affected",
            tree, "src/Ravia.PushNotifications/PushNotificationPolicies.cs", _note,
            required={"fmt.managed", "test.push", "test.ravia"},
            siblings=all_suites,
            required_scope="private",
            required_affected_filters={"test.ravia": _managed_terms("LaneDW3bBoundaryAbiAndZeroGcTests")},
            required_quick_filters={"test.push": _managed_terms("LaneDW3bPushTests Wave3B3EdgeCaseCoverageTests")},
            required_integration_extras=frozenset({"package.pack-optional"}),
            **quick("fmt.managed", "test.push"),
        ))

    if "src/Ravia.PushNotifications.Android/AndroidPushNotificationService.cs" in tree.files and "android.lean-push" in checks:
        out.append(edited(
            "push-android-private",
            "Private Push Android edit runs JNI/SDK audit and Core+Push lean probe without Video/Host.Android/iOS",
            tree, "src/Ravia.PushNotifications.Android/AndroidPushNotificationService.cs", _note,
            required={"fmt.managed", "build.strict", "test.tools"},
            siblings=all_suites,
            required_scope="private",
            required_affected_filters={"test.tools": _managed_terms("LaneDW3bBoundaryAbiAndZeroGcTests")},
            required_integration_extras=frozenset({
                "android.lean-push", "android.adapter-consumers", "aot.mobile-android", "package.pack-optional",
            }),
            forbidden_integration_extras=frozenset({
                "android.consumers", "android.lean-billing", "android.lean-webview", "aot.mobile-ios", "build.ios",
            }),
            **quick("fmt.managed", "test.tools"),
        ))

    return out
