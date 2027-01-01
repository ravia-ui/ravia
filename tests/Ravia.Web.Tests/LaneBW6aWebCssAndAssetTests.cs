using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneBW6aWebCssAndAssetTests
{
    private sealed class AssetAndIconFixture : RaviaComponent, IRaviaWebRenderable
    {
        public ImageSource ImageSrc { get; set; }
        public RaviaIconAsset? IconAssetValue { get; set; }
        public string RawImageUri { get; set; } = string.Empty;
        public byte[] RawIconSrcUtf8 { get; set; } = Array.Empty<byte>();
        public string BoxClass { get; set; } = "w-[100px] sm:w-[320px]";

        public void Refresh() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Text(Style.Default, "fallback"u8, selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, BoxClass);
            if (!string.IsNullOrEmpty(RawImageUri))
            {
                b.Image(selfId.Value, 2u, "w-8 h-8"u8, RawImageUri, alt: "RawUri");
            }

            if (ImageSrc.Kind != ImageSourceKind.None)
            {
                b.Image(selfId.Value, 3u, "w-6 h-6"u8, ImageSrc, alt: "TypedSrc");
            }

            if (IconAssetValue is not null)
            {
                b.IconAsset(selfId.Value, 4u, "w-5 h-5"u8, IconAssetValue, ariaLabel: "AssetIcon", testId: "ic-asset");
            }

            if (RawIconSrcUtf8.Length > 0)
            {
                b.IconSrc(selfId.Value, 5u, "w-5 h-5"u8, RawIconSrcUtf8, ariaLabel: "RawSrcIcon", testId: "ic-rawsrc");
            }

            b.CloseElement();
        }
    }

    // Must-Fail Matrix Row #4 (Runtime half) + Row #7 (Runtime XSS & Hot Reload)
    [Fact]
    public void AssetUriResolution_ResolvesLocalExternalIconAssetAndSvgMarkupZeroReflection()
    {
        try
        {
            RaviaWebAssetRegistry.ResetForTests();
            RaviaWebAssetRegistry.SetDefaultPackageId("MyApp.Web");
            RaviaWebAssetRegistry.RegisterPackage(
                "MyApp.Web",
                typeof(LaneBW6aWebCssAndAssetTests).Assembly,
                ["assets/logo.svg"]);
            RaviaWebAssetRegistry.RegisterPackage(
                "ExtDesign.Kit",
                typeof(RaviaWebHost).Assembly,
                ["assets/icons/bell.svg", "assets/hero.png"]);

            Assert.Equal("_content/MyApp.Web/assets/logo.svg", RaviaWebAssetRegistry.ResolveAssetUrl("asset://assets/logo.svg"));
            Assert.Equal("_content/MyApp.Web/assets/logo.svg", RaviaWebAssetRegistry.ResolveAssetUrl("asset://MyApp.Web/assets/logo.svg"));
            Assert.Equal("_content/ExtDesign.Kit/assets/hero.png", RaviaWebAssetRegistry.ResolveAssetUrl("asset://ExtDesign.Kit/assets/hero.png"));

            // Round 1 Regression (Fix #10): non-BMP surrogate pair in asset path encodes cleanly without U+FFFD corruption.
            Assert.Equal("_content/MyApp.Web/assets/🚀.svg", RaviaWebAssetRegistry.ResolveAssetUrl("asset://MyApp.Web/assets/🚀.svg"));

            // Traversal and unsafe schemes rejected.
            Assert.Equal(string.Empty, RaviaWebAssetRegistry.ResolveAssetUrl("asset://MyApp.Web/../secret.txt"));
            Assert.Equal(string.Empty, RaviaWebAssetRegistry.ResolveAssetUrl("javascript:alert(1)"));
            Assert.Equal(string.Empty, RaviaWebAssetRegistry.ResolveAssetUrl("vbscript:msgbox(1)"));
            Assert.Equal(string.Empty, RaviaWebAssetRegistry.ResolveAssetUrl("data:text/html,<script>alert(1)</script>"));

            // Render ImageSource.FromEmbedded, ImageSource.FromSvgMarkup, malicious SVG, and RaviaIconAsset.
            using var backend = new InMemoryWebDomBackend();
            using var host = new RaviaWebHost(backend);

            var fixture = new AssetAndIconFixture
            {
                RawImageUri = "asset://ExtDesign.Kit/assets/hero.png",
                ImageSrc = ImageSource.FromSvgMarkup("badge", "<svg version='1.1' viewBox='0 0 24 24'><polygon points='0,0 10,10'/><circle cx='12' cy='12' r='10'/></svg>"),
                IconAssetValue = RaviaIconAsset.FromSvgText("M12 2L19 21L12 17L5 21Z"),
                RawIconSrcUtf8 = "asset://ExtDesign.Kit/assets/icons/bell.svg"u8.ToArray(),
            };

            host.MountRoot(fixture);
            string html = backend.RenderHtmlSnapshot();

            Assert.Contains("src=\"_content/ExtDesign.Kit/assets/hero.png\"", html, StringComparison.Ordinal);
            Assert.Contains("src=\"data:image/svg+xml;utf8,", html, StringComparison.Ordinal);
            Assert.Contains("data-ravia-icon-src=\"data:image/svg+xml;utf8,%3Csvg%20xmlns%3D%27", html, StringComparison.Ordinal);
            // Round 1 Regression (Fix #1): percent-encode single quotes inside icon data URL so isSafeIconUrl accepts it!
            int iconAttrIdx = html.IndexOf("data-ravia-icon-src=\"data:image/svg+xml;utf8,", StringComparison.Ordinal);
            int iconAttrEnd = html.IndexOf('"', iconAttrIdx + "data-ravia-icon-src=\"".Length);
            string iconDataUrl = html.Substring(iconAttrIdx + "data-ravia-icon-src=\"".Length, iconAttrEnd - (iconAttrIdx + "data-ravia-icon-src=\"".Length));
            Assert.DoesNotContain("'", iconDataUrl, StringComparison.Ordinal);
            Assert.Contains("data-ravia-icon-src=\"_content/ExtDesign.Kit/assets/icons/bell.svg\"", html, StringComparison.Ordinal);
            Assert.Contains("aria-label=\"AssetIcon\"", html, StringComparison.Ordinal);
            Assert.Contains("data-testid=\"ic-asset\"", html, StringComparison.Ordinal);

            // Embedded ImageSource resolves via Assembly -> PackageId without reflection.
            fixture.ImageSrc = ImageSource.FromEmbedded(typeof(RaviaWebHost).Assembly, "assets/icons/bell.svg");
            fixture.Refresh();
            host.RenderFrame();
            string embeddedHtml = backend.RenderHtmlSnapshot();
            Assert.Contains("src=\"_content/ExtDesign.Kit/assets/icons/bell.svg\"", embeddedHtml, StringComparison.Ordinal);

            // Round 1 Regression (Fix #7): general on[a-z]+\s*=, <foreignObject>, vbscript:, and IconSrc javascript: are all rejected!
            string[] unsafeSvgs =
            [
                "<svg><script>alert(1)</script></svg>",
                "<svg><animate onbegin=\"alert(1)\"/></svg>",
                "<svg onpointerenter = \"alert(1)\"/>",
                "<svg><foreignObject><div/></foreignObject></svg>",
                "<svg><a href=\"vbscript:msgbox(1)\"/></svg>",
            ];

            for (int i = 0; i < unsafeSvgs.Length; i++)
            {
                fixture.ImageSrc = ImageSource.FromSvgMarkup($"bad-{i}", unsafeSvgs[i]);
                fixture.RawImageUri = "javascript:alert(1)";
                fixture.RawIconSrcUtf8 = "javascript:alert(1)"u8.ToArray();
                fixture.Refresh();
                host.RenderFrame();
                string sanitizedHtml = backend.RenderHtmlSnapshot();
                Assert.DoesNotContain("javascript:", sanitizedHtml, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("data:image/svg+xml;utf8,%3Csvg%3E%3Cscript", sanitizedHtml, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("onbegin", sanitizedHtml, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("onpointerenter", sanitizedHtml, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("foreignObject", sanitizedHtml, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("vbscript", sanitizedHtml, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            RaviaWebAssetRegistry.ResetForTests();
        }
    }

    // Nice-to-have: RaviaWebAssetRegistry.TryOpenEmbeddedStream fallback
    [Fact]
    public void AssetRegistry_TryOpenEmbeddedStream_ReturnsFalseForUnknownAndRejectsTraversal()
    {
        try
        {
            RaviaWebAssetRegistry.ResetForTests();
            RaviaWebAssetRegistry.RegisterPackage(
                "StreamPkg",
                typeof(LaneBW6aWebCssAndAssetTests).Assembly,
                ["assets/missing.png"]);

            Assert.False(RaviaWebAssetRegistry.TryOpenEmbeddedStream("StreamPkg", "../escape.png", out Stream? badStream));
            Assert.Null(badStream);
            Assert.False(RaviaWebAssetRegistry.TryOpenEmbeddedStream("UnknownPkg", "assets/a.png", out Stream? unknownStream));
            Assert.Null(unknownStream);
        }
        finally
        {
            RaviaWebAssetRegistry.ResetForTests();
        }
    }
}
