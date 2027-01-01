using System.Text.Json;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed class M4d2PreviewRunnerAndRedlineTests
{
    [RaviaPreview(Name = "M4d2InlinePreview", Group = "Unit", Viewports = ["phone"], Themes = ["dark"])]
    internal sealed class DisposablePreviewCard : RaviaComponent, IDisposable
    {
        public bool WasDisposed { get; private set; }
        public bool ForceTinyTouchTarget { get; init; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(16f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            uint rootNode = b.OpenCol(in rootStyle, selfId.Value, 1u);
            b.SetTestId(rootNode, selfId.Value, 1u, "preview-root");

            Style btnStyle = FrameBuilder.ButtonDefaultStyle with
            {
                Width = Dimension.Px(ForceTinyTouchTarget ? 20f : 140f),
                Height = Dimension.Px(ForceTinyTouchTarget ? 20f : 48f),
                Background = ColorToken.FromTheme(ThemeColorId.Accent),
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                FontSize = 14f,
            };
            uint btnNode = b.OpenButton(in btnStyle, selfId.Value, 2u, eventSlotId: 0);
            b.SetTestId(btnNode, selfId.Value, 2u, "primary-action");
            Style txtStyle = Style.Default with { TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary), FontSize = 14f };
            _ = b.Text(in txtStyle, "Save Note"u8, selfId.Value, 3u);
            b.CloseButton();

            b.CloseCol();
        }

        public void Dispose() => WasDisposed = true;
    }

    [Fact]
    public void PreviewViewportSpec_ParsesPresetsCustomDimsThemesAndSafeSlugs()
    {
        Assert.Equal(PreviewViewportSpec.Phone, PreviewViewportSpec.Parse("phone"));
        Assert.Equal(PreviewViewportSpec.Tablet, PreviewViewportSpec.Parse("TABLET"));
        Assert.Equal(PreviewViewportSpec.Desktop, PreviewViewportSpec.Parse("desktop"));

        PreviewViewportSpec custom = PreviewViewportSpec.Parse("412x915@2.5:touch");
        Assert.Equal(412f, custom.LogicalWidth);
        Assert.Equal(915f, custom.LogicalHeight);
        Assert.Equal(2.5f, custom.DpiScale);
        Assert.Equal(InputModality.Touch, custom.InputModality);

        PreviewViewportSpec pointer = PreviewViewportSpec.Parse("1440x900@2:pointer");
        Assert.Equal(InputModality.Pointer, pointer.InputModality);
        Assert.Equal(2f, pointer.DpiScale);

        Assert.False(PreviewViewportSpec.TryParse("", out _, out _));
        Assert.False(PreviewViewportSpec.TryParse("99999x100", out _, out _));
        Assert.False(PreviewViewportSpec.TryParse("400x400@9", out _, out _));
        Assert.False(PreviewViewportSpec.TryParse("400x400:stylus", out _, out _));
        Assert.Throws<FormatException>(() => PreviewViewportSpec.Parse("bogus"));

        Assert.True(PreviewViewportSpec.TryParseTheme("light", out RaviaThemeMode light, out _));
        Assert.Equal(RaviaThemeMode.Light, light);
        Assert.True(PreviewViewportSpec.TryParseTheme("DARK", out RaviaThemeMode dark, out _));
        Assert.Equal(RaviaThemeMode.Dark, dark);
        Assert.False(PreviewViewportSpec.TryParseTheme("sepia", out _, out _));

        Assert.Equal("note-card-png", PreviewViewportSpec.Slugify("../Note Card!?.png"));
        Assert.Equal("preview", PreviewViewportSpec.Slugify("///..."));
    }

    [Fact]
    public async Task PreviewRunner_RendersPngRedlineLayoutLintAndIndex_WithSlugDedupDisposalAndErrorIsolation()
    {
        string outDir = Path.Combine(Path.GetTempPath(), "ravia_m4d2_preview_runner_" + Guid.NewGuid().ToString("N"));
        try
        {
            DisposablePreviewCard? createdA = null;
            DisposablePreviewCard? createdB = null;
            RaviaPreviewDescriptor[] descriptors =
            [
                new(
                    name: "Note Card",
                    group: "Screens",
                    sourceTypeName: typeof(DisposablePreviewCard).FullName!,
                    sourceMemberName: null,
                    viewports: ["320x240@1:touch"],
                    themes: ["light", "dark"],
                    factory: () =>
                    {
                        createdA = new DisposablePreviewCard { ForceTinyTouchTarget = true };
                        return createdA;
                    }),
                new(
                    name: "Note-Card",
                    group: "Screens",
                    sourceTypeName: typeof(DisposablePreviewCard).FullName!,
                    sourceMemberName: "CreateAlt",
                    viewports: ["320x240@1:touch"],
                    themes: ["dark"],
                    factory: () =>
                    {
                        createdB = new DisposablePreviewCard { ForceTinyTouchTarget = false };
                        return createdB;
                    }),
                new(
                    name: "ExplodingPreview",
                    group: "Errors",
                    sourceTypeName: "App.Broken",
                    sourceMemberName: "Throw",
                    viewports: ["phone"],
                    themes: ["dark"],
                    factory: () => throw new InvalidOperationException("Boom inside factory")),
                new(
                    name: "FilteredOut",
                    group: "Other",
                    sourceTypeName: "App.Other",
                    sourceMemberName: null,
                    viewports: ["phone"],
                    themes: ["dark"],
                    factory: () => new DisposablePreviewCard()),
            ];

            PreviewRunManifest manifest = await RaviaPreviewRunner.RenderAllAsync(
                descriptors,
                new PreviewRunOptions
                {
                    OutputDirectory = outDir,
                    Filter = "*Note*",
                    EmitRedlines = true,
                    RunVisualLinter = true,
                });

            Assert.Equal(3, manifest.TotalArtifacts);
            Assert.Equal(0, manifest.TotalErrors);
            Assert.True(manifest.TotalLintViolations > 0);
            Assert.True(createdA?.WasDisposed);
            Assert.True(createdB?.WasDisposed);

            // Verify slug collision deduplication between "Note Card" and "Note-Card" dark artifacts.
            string[] slugs = manifest.Artifacts.Select(static a => a.Slug).ToArray();
            Assert.Equal(slugs.Length, slugs.Distinct(StringComparer.Ordinal).Count());

            foreach (PreviewArtifactEntry entry in manifest.Artifacts)
            {
                string pngPath = Path.Combine(outDir, entry.PngFile);
                string redlinePath = Path.Combine(outDir, entry.RedlinePngFile!);
                string layoutPath = Path.Combine(outDir, entry.LayoutJsonFile);
                string lintPath = Path.Combine(outDir, entry.LintJsonFile!);

                Assert.True(File.Exists(pngPath));
                Assert.True(File.Exists(redlinePath));
                Assert.True(File.Exists(layoutPath));
                Assert.True(File.Exists(lintPath));

                RgbaImage clean = RgbaImage.LoadPng(pngPath);
                RgbaImage redline = RgbaImage.LoadPng(redlinePath);
                Assert.Equal(clean.Width, redline.Width);
                Assert.Equal(clean.Height, redline.Height);
                Assert.False(clean.Pixels.AsSpan().SequenceEqual(redline.Pixels));

                UiTreeSnapshot tree = LayoutGeometryJson.Deserialize(File.ReadAllText(layoutPath));
                Assert.True(tree.TotalNodeCount >= 3);
            }

            // Re-run unfiltered to verify throwing preview is isolated into manifest.Errors without aborting.
            string errDir = Path.Combine(outDir, "with-errors");
            PreviewRunManifest errManifest = await RaviaPreviewRunner.RenderAllAsync(
                descriptors,
                new PreviewRunOptions
                {
                    OutputDirectory = errDir,
                    ViewportsOverride = [new PreviewViewportSpec("tiny", 240f, 180f, 1f, InputModality.Pointer)],
                    ThemesOverride = [RaviaThemeMode.Dark],
                    EmitRedlines = false,
                    RunVisualLinter = false,
                });

            Assert.Equal(3, errManifest.TotalArtifacts);
            Assert.Equal(1, errManifest.TotalErrors);
            Assert.Equal("ExplodingPreview", errManifest.Errors[0].Name);
            Assert.Contains("Boom inside factory", errManifest.Errors[0].Message, StringComparison.Ordinal);

            string indexJson = File.ReadAllText(Path.Combine(errDir, "index.json"));
            PreviewRunManifest? roundTripped = JsonSerializer.Deserialize(indexJson, RaviaTestingJsonContext.Default.PreviewRunManifest);
            Assert.NotNull(roundTripped);
            Assert.Equal(3, roundTripped!.TotalArtifacts);
            Assert.Equal(1, roundTripped.TotalErrors);
        }
        finally
        {
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, recursive: true);
            }
        }
    }

    [Fact]
    public void PreviewAnnotatedComponent_MaintainsZeroGcSteadyStateRender()
    {
        using var card = new DisposablePreviewCard();
        using RaviaTestHost<DisposablePreviewCard> host = RaviaTestHost.Create(
            card,
            new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, DpiScale = 2f });

        ZeroGcAssert.AssertZeroAllocations(() => _ = host.StepFrame(), warmupIterations: 3, measuredIterations: 10, label: "M4d2PreviewComponent");
    }

    private sealed class TestPreviewProvider : IRaviaPreviewProvider
    {
        public void Collect(ICollection<RaviaPreviewDescriptor> target)
        {
            target.Add(new RaviaPreviewDescriptor(
                "RegSample",
                "GroupB",
                typeof(DisposablePreviewCard).FullName!,
                "FromProvider",
                ["240x180@1:pointer"],
                ["dark"],
                static () => new DisposablePreviewCard(),
                typeof(TestPreviewProvider).Assembly));
        }
    }

    [Fact]
    public async Task PreviewRegistry_AndRunner_HandleProvidersDuplicatesInvalidSpecsNullFactoryAndWildcards()
    {
        RaviaPreviewRegistry.ClearForTests();
        var asm = typeof(M4d2PreviewRunnerAndRedlineTests).Assembly;
        var providerAttr = new RaviaPreviewProviderAttribute(typeof(TestPreviewProvider));
        Assert.Equal(typeof(TestPreviewProvider), providerAttr.ProviderType);

        var desc = new RaviaPreviewDescriptor(
            "RegSample",
            "GroupA",
            typeof(DisposablePreviewCard).FullName!,
            null,
            ["phone"],
            ["dark"],
            static () => new DisposablePreviewCard(),
            asm);

        RaviaPreviewRegistry.Register(desc);
        Assert.Single(RaviaPreviewRegistry.GetByAssembly(asm));
        Assert.Equal("RegSample", RaviaPreviewRegistry.GetAll()[0].Name);

        // RegisterProvider replaces existing same-named descriptor in-place.
        RaviaPreviewRegistry.RegisterProvider(new TestPreviewProvider());
        IReadOnlyList<RaviaPreviewDescriptor> updated = RaviaPreviewRegistry.GetByAssembly(asm);
        Assert.Single(updated);
        Assert.Equal("GroupB", updated[0].Group);

        string outDir = Path.Combine(Path.GetTempPath(), "ravia_m4d2_reg_runner_" + Guid.NewGuid().ToString("N"));
        try
        {
            // RenderRegisteredAsync + '?' wildcard filter.
            PreviewRunManifest regManifest = await RaviaPreviewRunner.RenderRegisteredAsync(
                new PreviewRunOptions
                {
                    OutputDirectory = outDir,
                    Filter = "Reg?ample",
                    EmitRedlines = false,
                    RunVisualLinter = false,
                });
            Assert.Equal(1, regManifest.TotalArtifacts);
            Assert.Equal(0, regManifest.TotalErrors);

            // Invalid viewport, invalid theme, and null-returning factory all isolate cleanly into Errors.
            RaviaPreviewDescriptor[] edgeDescriptors =
            [
                new("BadVp", "G", "App.A", null, ["not-a-vp"], ["dark"], static () => new DisposablePreviewCard()),
                new("BadTheme", "G", "App.B", null, ["240x180@1:pointer"], ["sepia"], static () => new DisposablePreviewCard()),
                new("NullFactory", "G", "App.C", null, [], [], static () => null!),
            ];
            PreviewRunManifest errManifest = await RaviaPreviewRunner.RenderAllAsync(
                edgeDescriptors,
                new PreviewRunOptions
                {
                    OutputDirectory = Path.Combine(outDir, "edges"),
                    Filter = "G",
                    EmitRedlines = false,
                    RunVisualLinter = false,
                });
            Assert.Equal(0, errManifest.TotalArtifacts);
            Assert.Equal(5, errManifest.TotalErrors); // BadVp (1) + BadTheme (1) + NullFactory across DefaultMatrix 3 viewports (3)
            Assert.Contains(errManifest.Errors, static e => e.Name == "BadVp");
            Assert.Contains(errManifest.Errors, static e => e.Name == "BadTheme");
            Assert.Contains(errManifest.Errors, static e => e.Name == "NullFactory");
        }
        finally
        {
            Assert.Equal(1, RaviaPreviewRegistry.UnregisterAssembly(asm));
            Assert.Empty(RaviaPreviewRegistry.GetByAssembly(asm));
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, recursive: true);
            }
        }
    }

    [Fact]
    public void PreviewRedlineRenderer_DrawsAllLintRuleBadgesAndClampsLongLabels()
    {
        byte[] raw = new byte[160 * 120 * 4];
        for (int i = 0; i < raw.Length; i += 4)
        {
            raw[i] = 20;
            raw[i + 1] = 24;
            raw[i + 2] = 32;
            raw[i + 3] = 255;
        }

        var img = new RgbaImage(160, 120, raw);
        var rootNode = new UiTreeNode
        {
            NodeIndex = 1,
            Kind = ElementKind.Container,
            TestId = "very-long-test-identifier-that-exceeds-twenty-eight-chars",
            IsVisible = true,
            IsInteractive = false,
            Bounds = new UiRect(4, 4, 150, 110),
            ClippedBounds = new UiRect(4, 4, 150, 110),
            Children =
            [
                new UiTreeNode
                {
                    NodeIndex = 2,
                    Kind = ElementKind.Container,
                    IsVisible = false,
                    IsInteractive = true,
                    Bounds = new UiRect(10, 10, 30, 30),
                },
                new UiTreeNode
                {
                    NodeIndex = 3,
                    Kind = ElementKind.Container,
                    IsVisible = true,
                    IsInteractive = true,
                    Bounds = new UiRect(10, 20, 60, 30),
                    ClippedBounds = new UiRect(10, 20, 60, 30),
                },
            ],
        };

        var tree = new UiTreeSnapshot
        {
            LogicalWidth = 160,
            LogicalHeight = 120,
            DpiScale = 1f,
            TotalNodeCount = 3,
            Roots = [rootNode],
        };

        var lint = new VisualLintReport(
            [
                new VisualLintViolation(VisualLintRule.ChildOverflow, 1, "ov", null, new UiRect(8, 12, 40, 20), "overflow"),
                new VisualLintViolation(VisualLintRule.TextTruncation, 2, "tr", null, new UiRect(52, 12, 40, 20), "trunc"),
                new VisualLintViolation(VisualLintRule.InteractiveOverlap, 3, "ol", null, new UiRect(8, 44, 40, 20), "overlap"),
                new VisualLintViolation(VisualLintRule.TouchTargetSize, 4, "tt", null, new UiRect(52, 44, 24, 24), "touch"),
                new VisualLintViolation(VisualLintRule.WcagContrast, 5, null, null, new UiRect(8, 76, 60, 20), "contrast"),
                new VisualLintViolation(VisualLintRule.WcagContrast, 6, "empty", null, new UiRect(0, 0, 0, 0), "empty-bounds"),
            ]);

        RgbaImage annotated = PreviewRedlineRenderer.Render(img, tree, lint);
        Assert.Equal(img.Width, annotated.Width);
        Assert.Equal(img.Height, annotated.Height);
        Assert.False(img.Pixels.AsSpan().SequenceEqual(annotated.Pixels));
    }
}
