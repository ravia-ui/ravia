"""DX3 W4 Lane A frozen independence acceptance fixtures (DataGrid, TreeView, ControlMetrics, Navigation, RichText)."""

import acceptance


def _terms(names):
    return frozenset("FullyQualifiedName~" + name for name in names.split())


def controls_navigation_richtext_fixtures(checks, tree, suites):
    """Frozen required/forbidden bounds for DataGrid, TreeView, ControlMetrics, Navigation, and RichText."""
    out = []
    engine = frozenset({"rust.coverage.default", "rust.coverage.three", "rust.coverage.m6b"})

    dg = "src/Ravia.Controls/DataGrid/DataGrid.Render.cs"
    if dg in tree.files and "test.controls.rendering" in checks:
        dg_render = _terms("DataGridTests LaneCW3bDataGridV2Tests LaneCW3bDataGridV2EditingTests")
        dg_state = _terms("LaneCW3bDataGridV2Tests LaneCW3bReviewRound1Tests LaneCW3bReviewRound2Tests")
        dg_ctrl_rend_all = dg_render | _terms(
            "LaneCW3bReviewRound1Tests LaneCW3bReviewRound2Tests LaneCW3bZeroGcAndLintTests "
            "LaneCW5aControlsAriaAndKeyboardTests"
        )
        out.append(acceptance.edited(
            "datagrid-corner-radius-private",
            "Private DataGrid corner-radius edit runs focused DataGrid render/state checks in quick, "
            "and owner plus real visual, accessibility, M4b, M16, and M7d.Web consumers in affected "
            "while forbidding Three, compiler, Maps, Video, lower units, and unrelated Integration cases",
            tree, dg, acceptance.swap(".WithBorderRadius(Corners.All(6f));", ".WithBorderRadius(Corners.All(8f));"),
            required={
                "fmt.managed", "test.controls", "test.controls.rendering", "test.rendering",
                "test.portable", "test.integration", "test.samples.m16", "test.samples.m7d.web",
                "test.tools", "test.web",
            },
            siblings=suites,
            also_forbidden=engine,
            required_scope="private",
            require_whole_affected=frozenset({"test.controls"}),
            required_affected_filters={
                "test.controls.rendering": dg_ctrl_rend_all,
                "test.rendering": _terms(
                    "LaneCM16CompositePartsTests LaneCM16ControlAdoptionTests "
                    "LaneCM16ControlInventoryTests Wave9CControlReviewRegressionTests"
                ),
                "test.portable": _terms("LaneCM16CompositePartsTests LaneCM16ControlInventoryTests"),
                "test.integration": _terms(
                    "LaneCW2PickersAndShowcaseTests LaneCW3bZeroGcAndLintTests LaneCW6aFxControlsAndLightSceneTests"
                ),
                "test.samples.m16": _terms(
                    "LaneCM16CompositePartsTests LaneCM16ControlAdoptionTests "
                    "LaneCM16ControlInventoryTests M16StartupTests PreWave9M16SyncTests"
                ),
                "test.samples.m7d.web": _terms(
                    "LaneCW5bWebRichTextA2UiShowcaseTests ParityScenarioCatalogSmokeTests Wave5CIntegrationTests"
                ),
                "test.tools": _terms("WebGpuLayoutDifferentialParityTests"),
                "test.web": _terms("WebGpuLayoutDifferentialParityTests"),
            },
            required_quick_checks=frozenset({"fmt.managed", "test.controls", "test.controls.rendering"}),
            forbidden_quick_checks=(suites - {"test.controls", "test.controls.rendering"}) | engine,
            required_quick_filters={
                "test.controls": dg_state,
                "test.controls.rendering": dg_render,
            },
        ))

    tv = "src/Ravia.Controls/TreeView/TreeView.Render.cs"
    if tv in tree.files and "test.controls.rendering" in checks:
        tv_render = _terms("LaneCW3aTreeDrawerMenuTests")
        tv_state = _terms("LaneCM16CompositePartsTests LaneCM16ControlInventoryTests")
        out.append(acceptance.edited(
            "treeview-private-render",
            "Private TreeView render edit runs focused TreeView render/state checks in quick, "
            "and owner plus real visual, M4b, and M16 consumers in affected while forbidding unrelated suites",
            tree, tv, acceptance.swap(".WithBorderRadius(Corners.All(8f))", ".WithBorderRadius(Corners.All(10f))"),
            required={
                "fmt.managed", "test.controls", "test.controls.rendering", "test.rendering",
                "test.portable", "test.integration", "test.samples.m16",
            },
            siblings=suites,
            also_forbidden=engine,
            required_scope="private",
            require_whole_affected=frozenset({"test.controls"}),
            required_affected_filters={
                "test.controls.rendering": tv_render | _terms("LaneCW3aPickersAndChipsTests"),
                "test.rendering": _terms(
                    "LaneCM16CompositePartsTests LaneCM16ControlAdoptionTests LaneCM16ControlInventoryTests"
                ),
                "test.portable": _terms("LaneCM16CompositePartsTests LaneCM16ControlInventoryTests"),
                "test.integration": _terms(
                    "LaneCW2PickersAndShowcaseTests LaneCW3aTreeDrawerMenuTests LaneCW6aFxControlsAndLightSceneTests"
                ),
                "test.samples.m16": _terms(
                    "LaneCM16CompositePartsTests LaneCM16ControlAdoptionTests "
                    "LaneCM16ControlInventoryTests M16StartupTests PreWave9M16SyncTests"
                ),
            },
            required_quick_checks=frozenset({"fmt.managed", "test.controls", "test.controls.rendering"}),
            forbidden_quick_checks=(suites - {"test.controls", "test.controls.rendering"}) | engine,
            required_quick_filters={
                "test.controls": tv_state,
                "test.controls.rendering": tv_render,
            },
        ))

    cm = "src/Ravia.Controls/ControlMetrics.cs"
    if cm in tree.files and "test.controls.rendering" in checks:
        out.append(acceptance.edited(
            "control-metrics-contract-wide",
            "Shared ControlMetrics contract edit preserves a wide route across Controls consumers",
            tree, cm, lambda s: s + "\n// contract edit\n",
            required={
                "fmt.managed", "test.controls", "test.controls.rendering", "test.rendering",
                "test.portable", "test.integration", "test.samples.m10", "test.samples.m14",
                "test.samples.m15", "test.samples.m16", "test.samples.m16.web", "test.samples.m7d.web",
                "test.a2ui", "test.web", "test.richtext",
            },
            siblings=frozenset({"test.three", "test.maps", "test.maplibre", "test.video", "test.navigation"}),
            required_scope="contract",
        ))

    nav = "src/Ravia.Navigation/NavLink.cs"
    if nav in tree.files and "test.navigation" in checks:
        out.append(acceptance.edited(
            "navigation-navlink-private",
            "Private NavLink edit runs ManagedOnly Ravia.Navigation.Tests in quick without Controls or Compiler, "
            "and real Navigation consumers in affected without Three, Maps, Video, RichText, or unrelated suites",
            tree, nav, lambda s: s + "\n// private navlink note\n",
            required={
                "fmt.managed", "test.navigation", "test.rendering", "test.controls.rendering",
                "test.integration", "test.web", "test.samples.m7d.web", "test.tools",
            },
            siblings=suites,
            also_forbidden=engine,
            required_scope="private",
            require_whole_affected=frozenset({"test.navigation"}),
            required_affected_filters={
                "test.controls.rendering": _terms("LaneCW3aTreeDrawerMenuTests"),
                "test.integration": _terms(
                    "LaneCW2PickersAndShowcaseTests LaneCW4NavLinkAndUniversalLinksTests LaneCW6aFxControlsAndLightSceneTests"
                ),
                "test.web": _terms(
                    "LaneBW3BrowserBridgesTests LaneBW6aSpaLinksTests LaneCW5aWebHistoryBridgeSyncTests"
                ),
                "test.samples.m7d.web": _terms(
                    "LaneBW6aWebCssAndAssetTests LaneCW5aWebHistoryBridgeSyncTests "
                    "ParityScenarioCatalogSmokeTests Wave5AWebCoverageTests Wave5BShowcaseAndCoverageTests"
                ),
                "test.tools": _terms(
                    "LaneDW3cRaviaViewAndZeroGcTests LaneEM9c3RegistrationAndDiagnosticsTests "
                    "LaneEW5aCngAndTemplateTests M4d2CliAndTemplatesTests"
                ),
            },
            required_quick_checks=frozenset({"fmt.managed", "test.navigation"}),
            forbidden_quick_checks=(suites - {"test.navigation"}) | engine,
            required_quick_filters={"test.navigation": _terms("NavigationControlsBehaviorTests.NavLink_")},
        ))

    nav_host = "src/Ravia.Navigation/NavHost.cs"
    if nav_host in tree.files and "test.navigation" in checks:
        out.append(acceptance.edited(
            "navigation-navhost-private",
            "Private NavHost edit runs mounted NavHost/ShellNavHost ManagedOnly behavior tests in quick "
            "and real Navigation consumers in affected",
            tree, nav_host, lambda s: s + "\n// private navhost note\n",
            required={
                "fmt.managed", "test.navigation", "test.rendering", "test.controls.rendering",
                "test.integration", "test.web", "test.samples.m7d.web", "test.tools",
            },
            siblings=suites,
            also_forbidden=engine,
            required_scope="private",
            require_whole_affected=frozenset({"test.navigation"}),
            required_quick_checks=frozenset({"fmt.managed", "test.navigation"}),
            forbidden_quick_checks=(suites - {"test.navigation"}) | engine,
            required_quick_filters={
                "test.navigation": _terms("NavigationControlsBehaviorTests.NavHost_ NavigationControlsBehaviorTests.ShellNavHost_"),
            },
        ))

    rt_doc = "src/Ravia.RichText/RichDocumentHtmlCodec.cs"
    if rt_doc in tree.files and "test.richtext" in checks:
        out.append(acceptance.edited(
            "richtext-codec-private",
            "Private RichDocumentHtmlCodec edit runs ManagedOnly Ravia.RichText.Tests in quick without native/Web/GPU, "
            "and real RichText consumers in affected without Three, compiler, Maps, Video, or Controls suites",
            tree, rt_doc, lambda s: s + "\n// private html codec note\n",
            required={
                "fmt.managed", "test.richtext", "test.rendering", "test.web", "test.samples.m7d.web",
                "test.samples.m14", "test.samples.m16", "test.macos", "test.a2ui", "test.integration",
                "test.tools",
            },
            siblings=suites,
            also_forbidden=engine,
            required_scope="private",
            require_whole_affected=frozenset({"test.richtext"}),
            required_affected_filters={
                "test.rendering": _terms(
                    "LaneCW5bRichTextAndA2UiAriaTests LaneCW7aControlsSoftwareParityTests "
                    "LaneDM16PlatformAppearanceTests LaneDW1MobileImeAndBridgeTests M6a2RichTextTests"
                ),
                "test.web": _terms(
                    "LaneCW5bWebRichTextA2UiShowcaseTests Wave5CIntegrationTests WebGpuLayoutDifferentialParityTests"
                ),
                "test.samples.m7d.web": _terms(
                    "LaneCW5bWebRichTextA2UiShowcaseTests ParityScenarioCatalogSmokeTests Wave5CIntegrationTests"
                ),
                "test.samples.m14": _terms(
                    "LaneCW7aControlsSoftwareParityTests LaneCW7aFxAndCapabilityFallbackTests"
                ),
                "test.samples.m16": _terms("LaneDM16PlatformAppearanceTests"),
                "test.macos": _terms("LaneDW1MobileImeAndBridgeTests"),
                "test.a2ui": _terms("LaneCW5bRichTextAndA2UiAriaTests"),
                "test.integration": _terms(
                    "LaneCW2PickersAndShowcaseTests LaneCW6aFxControlsAndLightSceneTests"
                ),
                "test.tools": _terms("WebGpuLayoutDifferentialParityTests"),
            },
            required_quick_checks=frozenset({"fmt.managed", "test.richtext"}),
            forbidden_quick_checks=(suites - {"test.richtext"}) | engine,
            required_quick_filters={"test.richtext": _terms("M6a2RichTextTests.RichDocumentHtmlCodec_")},
        ))

    rt_ed = "src/Ravia.RichText/RichTextEditor.Render.cs"
    if rt_ed in tree.files and "test.richtext" in checks:
        out.append(acceptance.edited(
            "richtext-editor-private",
            "Private RichTextEditor render edit runs focused RichTextEditor rendering checks in quick "
            "and real RichText consumers in affected without unrelated suites",
            tree, rt_ed, lambda s: s + "\n// private editor render note\n",
            required={
                "fmt.managed", "test.richtext", "test.rendering", "test.web", "test.samples.m7d.web",
                "test.samples.m14", "test.samples.m16", "test.macos", "test.a2ui", "test.integration",
                "test.tools",
            },
            siblings=suites,
            also_forbidden=engine,
            required_scope="private",
            require_whole_affected=frozenset({"test.richtext"}),
            required_quick_checks=frozenset({"fmt.managed", "test.rendering"}),
            forbidden_quick_checks=(suites - {"test.rendering"}) | engine,
            required_quick_filters={
                "test.rendering": _terms("M6a2RichTextTests LaneCW5bRichTextAndA2UiAriaTests"),
            },
        ))

    return out


def media_fixtures(checks, tree, suites):
    """DX3 W4 Lane B Media (Video, Android Video seek state, Audio, Camera) private routes."""
    out = []
    note = lambda text: text + "\n// Disposable W4 media private note.\n"
    synth = "src/Ravia.Video/SyntheticYuvVideoPlayer.cs"
    if synth in tree.files and "test.video" in checks:
        quick_video = _terms(
            "DrmVideoTests IdleAndAllocationTests LateResourceTests PlayerLifecycleTests "
            "PlayerParityTests SeekReentrancyTests SeekSiteTests VideoLifecycleFindingsTests"
        )
        out.append(acceptance.edited(
            "video-policy-private",
            "Private SyntheticYuvVideoPlayer edit runs test.video + filtered rendering/Three.Video consumers, forbidding unrelated apps and engine coverage",
            tree, synth, note,
            required={"fmt.managed", "test.video", "test.rendering", "test.three.video"},
            siblings=suites, required_scope="private",
            also_forbidden=frozenset({"rust.coverage.default", "rust.coverage.three", "rust.coverage.m6b"}),
            required_affected_filters={
                "test.rendering": _terms(
                    "FragmentsAndVideoControlTests LaneDW7bServiceFallbackTests "
                    "VideoAndNativeHostTests VideoHostLoopFindingsTests VideoZeroGcTests"
                ),
                "test.three.video": _terms("DynamicRenderTests DynamicTextureTests"),
            },
            required_quick_checks=frozenset({"fmt.managed", "test.video"}),
            forbidden_quick_checks=suites - {"test.video"},
            required_quick_filters={"test.video": quick_video},
        ))
    vid_factory = "src/Ravia.Video/RaviaVideo.cs"
    if vid_factory in tree.files and "test.video" in checks:
        out.append(acceptance.edited(
            "video-factory-private",
            "Private RaviaVideo factory edit retains packaged Acme.ExternalConsumer integration test alongside focused Video consumers",
            tree, vid_factory, note,
            required={
                "fmt.managed", "test.video", "test.rendering", "test.three.video",
                "test.ravia", "test.macos", "test.integration",
            },
            siblings=suites, required_scope="private",
            also_forbidden=frozenset({"rust.coverage.default", "rust.coverage.three", "rust.coverage.m6b"}),
            required_affected_filters={
                "test.integration": _terms("LaneDM9c2ExternalFixtureTests"),
                "test.ravia": _terms("LaneEM9c3RegistrationAndDiagnosticsTests"),
                "test.macos": _terms("M6a1AppBuilderAndBridgeTests"),
                "test.three.video": _terms("DynamicRenderTests DynamicTextureTests"),
            },
            required_quick_checks=frozenset({"fmt.managed", "test.video"}),
            forbidden_quick_checks=suites - {"test.video"},
        ))
    seek_state = "src/Ravia.Video.Android/AndroidPendingSeekState.cs"
    if seek_state in tree.files and "test.video" in checks and "android.consumers" in checks:
        quick_seek = _terms("AndroidVideoSeekStateTests SeekSiteTests.F5_ VideoLifecycleFindingsTests.F5_")
        out.append(acceptance.edited(
            "android-video-seek-state-private",
            "Private AndroidPendingSeekState edit selects linked seek tests and Video Android consumers without sibling adapters",
            tree, seek_state, note,
            required={"fmt.managed", "build.strict", "test.video", "test.tools", "test.macos", "test.rendering"},
            siblings=suites, required_scope="private",
            required_affected_filters={
                "test.video": quick_seek | _terms("AndroidVideoRegistrationTests"),
            },
            required_quick_checks=frozenset({"fmt.managed", "test.video"}),
            forbidden_quick_checks=suites - {"test.video"},
            required_quick_filters={"test.video": quick_seek},
            required_integration_extras=frozenset({"android.consumers", "aot.mobile-android", "package.verify"}),
        ))
    audio_focus = "src/Ravia.Audio/AudioFocusPolicy.cs"
    if audio_focus in tree.files and "test.audio" in checks:
        quick_audio = _terms(
            "LaneDW3aAudioTests LaneDW3aBoundaryAbiAndZeroGcTests LaneDW3aReviewRound1Tests LaneDW3aReviewRound2Tests"
        )
        out.append(acceptance.edited(
            "audio-policy-private",
            "Private AudioFocusPolicy edit selects test.audio and ManagedOnly Web Audio consumers, forbidding Camera, Video, Rendering, and Integration",
            tree, audio_focus, note,
            required={"fmt.managed", "test.audio", "test.web"},
            siblings=suites, required_scope="private",
            required_affected_filters={
                "test.web": _terms("LaneDM9c2WebPluginEntryPointsTests LaneDW5bAudioTests Wave5CWebMediaCoverageTests"),
            },
            required_quick_checks=frozenset({"fmt.managed", "test.audio"}),
            forbidden_quick_checks=suites - {"test.audio"},
            required_quick_filters={"test.audio": quick_audio},
        ))
    audio_capture = "src/Ravia.Audio/InMemoryAudioCapture.cs"
    if audio_capture in tree.files and "test.audio" in checks:
        out.append(acceptance.edited(
            "audio-capture-private",
            "Private InMemoryAudioCapture edit retains cross-feature MicrophoneArbiter test in Ravia.Tests",
            tree, audio_capture, note,
            required={"fmt.managed", "test.audio", "test.ravia"},
            siblings=suites, required_scope="private",
            required_affected_filters={"test.ravia": _terms("LaneDW3aAudioTests")},
            required_quick_checks=frozenset({"fmt.managed", "test.audio"}),
            forbidden_quick_checks=suites - {"test.audio"},
        ))
    mic_gate = "src/Ravia.Audio/MicrophonePermissionGate.cs"
    if mic_gate in tree.files and "test.audio" in checks:
        out.append(acceptance.edited(
            "audio-mic-gate-private",
            "Private MicrophonePermissionGate edit retains cross-feature Ravia.Tests and Web video/camera arbiter tests",
            tree, mic_gate, note,
            required={"fmt.managed", "test.audio", "test.ravia", "test.web"},
            siblings=suites, required_scope="private",
            required_affected_filters={
                "test.ravia": _terms("LaneDW3aAudioTests"),
                "test.web": _terms(
                    "LaneDM9c2WebPluginEntryPointsTests LaneDW5bAudioTests "
                    "LaneDW5bVideoAndCameraTests Wave5CWebMediaCoverageTests"
                ),
            },
            required_quick_checks=frozenset({"fmt.managed", "test.audio"}),
            forbidden_quick_checks=suites - {"test.audio"},
        ))
    sfx_pool = "src/Ravia.Audio/SoundEffectVoicePool.cs"
    if sfx_pool in tree.files and "test.audio" in checks:
        out.append(acceptance.edited(
            "audio-sfx-policy-private",
            "Private SoundEffectVoicePool edit retains M7d.Web zero-GC SFX gate alongside Audio and Web consumers",
            tree, sfx_pool, note,
            required={"fmt.managed", "test.audio", "test.web", "test.samples.m7d.web"},
            siblings=suites, required_scope="private",
            required_affected_filters={
                "test.samples.m7d.web": _terms("LaneDW5bTrimZeroGcAndJsHygieneTests"),
            },
            required_quick_checks=frozenset({"fmt.managed", "test.audio"}),
            forbidden_quick_checks=suites - {"test.audio"},
        ))
    audio_android = "src/Ravia.Audio.Android/AndroidAudioFocus.cs"
    if audio_android in tree.files and "android.lean-audio" in checks:
        out.append(acceptance.edited(
            "audio-android-private",
            "Private Audio Android edit runs Audio/Tools audits and Core+Audio lean probe without Video/Host.Android/siblings",
            tree, audio_android, note,
            required={"fmt.managed", "build.strict", "test.audio", "test.tools"},
            siblings=suites, required_scope="private",
            required_affected_filters={
                "test.audio": _terms("LaneDW3aBoundaryAbiAndZeroGcTests LaneDW3cAndroidMediaSessionTests"),
                "test.tools": _terms("LaneDW3aBoundaryAbiAndZeroGcTests LaneDW3cRaviaViewAndZeroGcTests"),
            },
            required_integration_extras=frozenset({
                "android.lean-audio", "android.adapter-consumers", "aot.mobile-android", "package.pack-optional",
            }),
            forbidden_integration_extras=frozenset({
                "android.consumers", "android.lean-camera", "android.lean-billing", "android.lean-webview", "android.lean-push", "aot.mobile-ios", "build.ios",
            }),
            required_quick_checks=frozenset({"fmt.managed", "test.audio"}),
            forbidden_quick_checks=suites - {"test.audio"},
        ))
    cam_plan = "src/Ravia.Camera/CameraStreamPlan.cs"
    if cam_plan in tree.files and "test.camera" in checks:
        quick_cam = _terms(
            "LaneDW3aCameraCaptureTests LaneDW3aReviewRound1Tests LaneEM9c3RegistrationAndDiagnosticsTests M6a2CameraTests"
        )
        out.append(acceptance.edited(
            "camera-policy-private",
            "Private CameraStreamPlan edit selects test.camera and forbids Audio, Video, Rendering, Integration, and Web",
            tree, cam_plan, note,
            required={"fmt.managed", "test.camera"},
            siblings=suites, required_scope="private",
            required_quick_checks=frozenset({"fmt.managed", "test.camera"}),
            forbidden_quick_checks=suites - {"test.camera"},
            required_quick_filters={"test.camera": quick_cam},
        ))
    cam_table = "src/Ravia.Camera/CameraDeviceTable.cs"
    if cam_table in tree.files and "test.camera" in checks:
        out.append(acceptance.edited(
            "camera-device-table-private",
            "Private CameraDeviceTable edit selects test.camera plus Web and M7d.Web zero-GC camera consumers without unrelated suites",
            tree, cam_table, note,
            required={"fmt.managed", "test.camera", "test.web", "test.samples.m7d.web"},
            siblings=suites, required_scope="private",
            required_affected_filters={
                "test.web": _terms("LaneDM15CameraAdapterTests LaneDM9c2WebPluginEntryPointsTests LaneDW5bVideoAndCameraTests Wave5CWebMediaCoverageTests"),
                "test.samples.m7d.web": _terms("LaneDW5bTrimZeroGcAndJsHygieneTests"),
            },
            required_quick_checks=frozenset({"fmt.managed", "test.camera"}),
            forbidden_quick_checks=suites - {"test.camera"},
        ))
    cam_paths = "src/Ravia.Camera/CameraCapturePaths.cs"
    if cam_paths in tree.files and "test.camera" in checks:
        out.append(acceptance.edited(
            "camera-capture-paths-private",
            "Private CameraCapturePaths edit retains residual Ravia.Tests camera capture and arbiter cases",
            tree, cam_paths, note,
            required={"fmt.managed", "test.camera", "test.ravia"},
            siblings=suites, required_scope="private",
            required_affected_filters={
                "test.ravia": _terms("LaneDW3aAudioTests LaneDW3aCameraCaptureTests M6a2CameraTests"),
            },
            required_quick_checks=frozenset({"fmt.managed", "test.camera"}),
            forbidden_quick_checks=suites - {"test.camera"},
        ))
    cam_view = "src/Ravia.Camera/CameraView.cs"
    if cam_view in tree.files and "test.camera" in checks:
        out.append(acceptance.edited(
            "camera-view-private",
            "Private CameraView edit retains M7d.Web zero-GC showcase alongside Camera, Ravia.Tests, and Web consumers",
            tree, cam_view, note,
            required={"fmt.managed", "test.camera", "test.ravia", "test.web", "test.samples.m7d.web"},
            siblings=suites, required_scope="private",
            required_affected_filters={
                "test.samples.m7d.web": _terms("LaneDW5bTrimZeroGcAndJsHygieneTests"),
            },
            required_quick_checks=frozenset({"fmt.managed", "test.camera"}),
            forbidden_quick_checks=suites - {"test.camera"},
        ))
    cam_android = "src/Ravia.Camera.Android/AndroidCameraService.cs"
    if cam_android in tree.files and "android.lean-camera" in checks:
        out.append(acceptance.edited(
            "camera-android-private",
            "Private Camera Android edit runs Camera/Tools audits and Core+Camera lean probe without Video/Host.Android/siblings",
            tree, cam_android, note,
            required={"fmt.managed", "build.strict", "test.camera", "test.tools"},
            siblings=suites, required_scope="private",
            required_affected_filters={
                "test.camera": _terms("LaneDW3aBoundaryAbiAndZeroGcTests LaneDW3aCameraCaptureTests"),
                "test.tools": _terms("AndroidListenerLifetimeTests LaneDW3aBoundaryAbiAndZeroGcTests LaneDW3bBoundaryAbiAndZeroGcTests"),
            },
            required_integration_extras=frozenset({
                "android.lean-camera", "android.adapter-consumers", "aot.mobile-android", "package.pack-optional",
            }),
            forbidden_integration_extras=frozenset({
                "android.consumers", "android.lean-audio", "android.lean-billing", "android.lean-webview", "android.lean-push", "aot.mobile-ios", "build.ios",
            }),
            required_quick_checks=frozenset({"fmt.managed", "test.camera"}),
            forbidden_quick_checks=suites - {"test.camera"},
        ))
    http_tile = "src/Ravia.Maps/Tiles/HttpMapTileSource.cs"
    if http_tile in tree.files and "test.maps" in checks:
        out.append(acceptance.edited(
            "maps-http-tile-source-private",
            "Private HttpMapTileSource edit selects Maps, Maps rendering, M14, and ManagedOnly Web Maps consumers without MapLibre",
            tree, http_tile, note,
            required={"fmt.managed", "test.maps", "test.rendering", "test.samples.m14", "test.web"},
            siblings=suites, required_scope="private",
            required_affected_filters={
                "test.rendering": _terms("Alpha3GapsG20G21Tests M5c1MapsProjectionGpxTests M5c1MapsRenderingTests"),
                "test.samples.m14": _terms("LaneDW7bServiceFallbackTests"),
                "test.web": _terms("LaneDW5bMapLibreAndMapsTests"),
            },
            required_quick_checks=frozenset({"fmt.managed", "test.maps"}),
            forbidden_quick_checks=suites - {"test.maps"},
        ))
    return out
