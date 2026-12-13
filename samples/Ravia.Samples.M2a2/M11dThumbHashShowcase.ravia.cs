namespace Ravia.Samples.M2a2;

/// <summary>
/// Interactive <c>M11d</c> gallery demonstrating zero-GC <c>ThumbHash</c>, <c>BlurHash</c>,
/// <c>TransitionMs</c> GPU cross-fade, cold async vs. warm-cache zero-flicker remounts, and
/// <see cref="AccessibilityPreferences.PrefersReducedMotion"/> snapping.
/// </summary>
public sealed partial class M11dThumbHashShowcase : RaviaComponent
{
    /// <summary>Canonical 19-byte landscape sunset <c>ThumbHash</c>.</summary>
    public const string LandscapeThumbHash = "4CcGbJaAh4dyiIh4eHeGgKcHiA==";

    /// <summary>Canonical 19-byte portrait ocean/forest <c>ThumbHash</c>.</summary>
    public const string PortraitThumbHash = "3XUFTApwR4eHeIeHd4iGjzcIeA==";

    /// <summary>Canonical 25-byte alpha-channel badge <c>ThumbHash</c>.</summary>
    public const string AlphaThumbHash = "5vOABQA3+mx2d4eEqMCHBHh3CFiIh3CJWA==";

    /// <summary>Canonical Wolt 4×3 <c>BlurHash</c>.</summary>
    public const string SampleBlurHash = "LEHV6nWB2yk8pyo0adR*.7kCMdnj";

    private int _transitionMs = 180;
    private int _generation = 1;
    private uint _remountSalt;
    private int _loadedCount;
    private bool _reducedMotion;
    private bool _previewMode;

    private ImageSource _landscapeSource;
    private ImageSource _portraitSource;
    private ImageSource _alphaSource;
    private ImageSource _blurHashSource;
    private ImageSource _solidSource;
    private readonly ImageSource _settledLandscapeSource;
    private readonly ImageSource _settledAlphaSource;

    /// <summary>Optional owning <see cref="ComponentHost"/> for live animation/placeholder telemetry and reduced-motion toggle.</summary>
    [Parameter]
    public ComponentHost? Host { get; set; }

    /// <summary>Initializes the <c>M11d</c> ThumbHash &amp; BlurHash showcase.</summary>
    public M11dThumbHashShowcase()
    {
        _settledLandscapeSource = ImageSource.FromBytes("ravia://m11d/preview-landscape", ProceduralPngs.CreateHeroBannerPng());
        _settledAlphaSource = ImageSource.FromBytes("ravia://m11d/preview-alpha", ProceduralPngs.CreateLogoPng());
        RebuildGenerationSources();
    }

    /// <summary>
    /// Static preview factory pairing unresolved <c>https://demo.ravia.local/...</c> placeholder cards
    /// (verifying live <c>ThumbHash</c>/<c>BlurHash</c> rendering under <c>SynchronousMode</c>) with
    /// embedded <see cref="ImageSource.FromBytes"/> settled full-resolution cards.
    /// </summary>
    [RaviaPreview(Name = "M11dThumbHashGallery", Group = "Images", Viewports = ["desktop"], Themes = ["light", "dark"])]
    public static RaviaComponent CreateGalleryPreview() => new M11dThumbHashShowcase { _previewMode = true };

    private string ReducedMotionLabel =>
        _reducedMotion ? "PrefersReducedMotion: ON" : "PrefersReducedMotion: OFF";

    private int ActiveAnimationsCount => Host?.Animations.ActiveCount ?? 0;

    private int CachedPlaceholdersCount => Host?.Images?.PlaceholderEntryCount ?? 0;

    private uint CardKey(uint cardId) => ((_remountSalt & 0xFFFFu) << 16) | cardId;

    private void RebuildGenerationSources()
    {
        _landscapeSource = ImageSource.FromUri($"https://demo.ravia.local/landscape?gen={_generation}");
        _portraitSource = ImageSource.FromUri($"https://demo.ravia.local/portrait?gen={_generation}");
        _alphaSource = ImageSource.FromUri($"https://demo.ravia.local/alpha?gen={_generation}");
        _blurHashSource = ImageSource.FromUri($"https://demo.ravia.local/blurhash?gen={_generation}");
        _solidSource = ImageSource.FromUri($"https://demo.ravia.local/solid?gen={_generation}");
    }

    private void HandleSelect0Ms()
    {
        _transitionMs = 0;
        StateHasChanged();
    }

    private void HandleSelect180Ms()
    {
        _transitionMs = 180;
        StateHasChanged();
    }

    private void HandleSelect500Ms()
    {
        _transitionMs = 500;
        StateHasChanged();
    }

    private void HandleColdReload()
    {
        DelayedDemoImageFetcher.SimulatedDelayMs = 450;
        _generation++;
        _loadedCount = 0;
        RebuildGenerationSources();
        StateHasChanged();
    }

    private void HandleWarmRemount()
    {
        DelayedDemoImageFetcher.SimulatedDelayMs = 0;
        _remountSalt++;
        StateHasChanged();
    }

    private void HandleToggleReducedMotion()
    {
        _reducedMotion = !_reducedMotion;
        Host?.Animations.SetReducedMotion(_reducedMotion, Host);
        StateHasChanged();
    }

    private void HandleCardLoaded()
    {
        _loadedCount++;
        StateHasChanged();
    }
}
