namespace Ravia.Samples.M2a2;

internal sealed record FeedRow(int Id, string Title, string Subtitle, ImageSource AvatarSource);

/// <summary>Root showcase component for Milestone 2a.2 bounded images and macOS IME composition.</summary>
public sealed partial class App : RaviaComponent
{
    private const uint SearchInputKey = 101u;

    private readonly ImageSource _heroSource;
    private readonly List<FeedRow> _allItems;
    private readonly List<FeedRow> _visibleItems;

    private string _query = string.Empty;
    private string _statusText = "Hero loading...";
    private int _filterVersion;
    private int _trimCount;
    private int _activeTab;
    private bool _m8bPaused;
    private ComponentHost? _host;
    private string _showcaseToggleLabel = "M8b Graphics";
    private string _thumbHashToggleLabel = "ThumbHash";

    /// <summary>Initializes the M2a.2 sample gallery with procedural PNG assets.</summary>
    public App()
    {
        _heroSource = ImageSource.FromBytes("ravia://m2a2/hero", ProceduralPngs.CreateHeroBannerPng());

        // Pre-generate 24 distinct 64x64 shelf-atlas avatar tiles reused across 1,000 rows.
        ImageSource[] avatars = new ImageSource[24];
        for (int i = 0; i < avatars.Length; i++)
        {
            avatars[i] = ImageSource.FromBytes($"ravia://m2a2/avatar/{i}", ProceduralPngs.CreateAvatarPng(i));
        }

        _allItems = new List<FeedRow>(1000);
        for (int i = 0; i < 1000; i++)
        {
            string category = (i % 4) switch
            {
                0 => "GPU Pipeline",
                1 => "Shelf Atlas",
                2 => "IME Composition",
                _ => "Zero-GC Layout",
            };
            _allItems.Add(new FeedRow(
                i + 1,
                $"Asset #{i + 1:D4} — {category}",
                $"Tier-1 64x64 shelf avatar #{(i % avatars.Length) + 1} • 1 single-pass draw call",
                avatars[i % avatars.Length]));
        }

        _visibleItems = new List<FeedRow>(_allItems);
    }

    private void HandleSearchInput(in UiEvent e)
    {
        string next = GetInputText(in e);
        if (string.Equals(next, _query, StringComparison.Ordinal))
        {
            return;
        }

        _query = next;
        _visibleItems.Clear();
        if (string.IsNullOrWhiteSpace(_query))
        {
            _visibleItems.AddRange(_allItems);
        }
        else
        {
            for (int i = 0; i < _allItems.Count; i++)
            {
                FeedRow row = _allItems[i];
                if (row.Title.Contains(_query, StringComparison.OrdinalIgnoreCase) ||
                    row.Subtitle.Contains(_query, StringComparison.OrdinalIgnoreCase))
                {
                    _visibleItems.Add(row);
                }
            }
        }

        _filterVersion++;
        StateHasChanged();
    }

    private void HandleHeroLoaded()
    {
        _statusText = _trimCount > 0
            ? $"Trim #{_trimCount} complete — visible textures re-staged (640x200 standalone tier)"
            : "Hero decoded & staged (640x200 standalone tier)";
        StateHasChanged();
    }

    private void HandleImageError()
    {
        _statusText = "Image decode error";
        StateHasChanged();
    }

    /// <summary>Attaches the live <see cref="ComponentHost"/> for showcase telemetry and reduced-motion toggling.</summary>
    public void AttachHost(ComponentHost? host) => _host = host;

    /// <summary>Switches between the default feed tab and the interactive <c>M8b</c> vector/media showcase.</summary>
    public void SetM8bShowcaseActive(bool active, bool paused = false)
    {
        _activeTab = active ? 1 : 0;
        _m8bPaused = paused;
        SyncTabLabels();
        StateHasChanged();
    }

    private void HandleToggleShowcase()
    {
        _activeTab = _activeTab == 1 ? 0 : 1;
        SyncTabLabels();
        StateHasChanged();
    }

    private void HandleToggleThumbHash()
    {
        _activeTab = _activeTab == 2 ? 0 : 2;
        SyncTabLabels();
        StateHasChanged();
    }

    private void SyncTabLabels()
    {
        _showcaseToggleLabel = _activeTab == 1 ? "Feed View" : "M8b Graphics";
        _thumbHashToggleLabel = _activeTab == 2 ? "Feed View" : "ThumbHash";
    }

    private void HandleTrimCache()
    {
        _trimCount++;
        TrimImageCache(aggressive: true);
        _statusText = $"Aggressive GPU image cache trim #{_trimCount} executed";
        StateHasChanged();
    }
}
