using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW3aPickersAndChipsTests
{
    public readonly record struct ValueCity(int Code, string Name, string Region);

    // Must-Fail #1
    [Fact]
    public async Task LaneCW3a_ZeroGc_SteadyState_AllControls()
    {
        using RaviaTestHost<ZeroGcAllControlsScene> host = RaviaTestHost.Create(
            new ZeroGcAllControlsScene(),
            new RaviaTestHostOptions { LogicalWidth = 1280f, LogicalHeight = 900f });
        _ = host.PumpAndSettle();

        // Warm up steady-state render, hover, scroll, and keyboard paths.
        for (int i = 0; i < 4; i++)
        {
            host.Root.MarkDirty();
            _ = host.PumpAndSettle();
        }

        // Measure 0 B GC across steady-state full render + pointer hover move across all controls.
        int step = 0;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            float y = 60f + ((step++ & 3) * 40f);
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 180f, y));
            host.Root.MarkDirty();
            host.Pump();
        }, warmupIterations: 3, measuredIterations: 10);

        // Open 10k Select popover and verify 0 B GC on steady-state scroll + Down/Up highlight navigation.
        await host.TapAsync(UiTarget.ByKey("zgc-select"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.SelectRef!.IsOpen);

        int keyStep = 0;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            KeyCode k = (keyStep++ & 1) == 0 ? KeyCode.Down : KeyCode.Up;
            _ = host.Controller.HandleKeyDown(k);
            host.Pump();
        }, warmupIterations: 4, measuredIterations: 10);

        await host.SendKeyAsync(KeyCode.Escape);
        _ = host.PumpAndSettle();

        // Open nested Menu and verify 0 B GC on steady-state Down/Up navigation.
        host.Root.MenuOpen = true;
        host.Root.MarkDirty();
        _ = host.PumpAndSettle();
        Assert.True(host.Root.MenuRef!.IsOpen);

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            KeyCode k = (keyStep++ & 1) == 0 ? KeyCode.Down : KeyCode.Up;
            _ = host.Controller.HandleKeyDown(k);
            host.Pump();
        }, warmupIterations: 4, measuredIterations: 10);

        // Verify 0 B GC steady-state TreeView scroll.
        host.Root.MenuOpen = false;
        host.Root.MarkDirty();
        _ = host.PumpAndSettle();

        UiElementRef? treeEl = await host.FindByKeyAsync("zgc-tree");
        Assert.NotNull(treeEl);
        float tx = treeEl.ClippedBounds.CenterX;
        float ty = treeEl.ClippedBounds.CenterY;

        int scrollStep = 0;
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            float dy = (scrollStep++ & 1) == 0 ? -120f : 120f;
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Scroll, tx, ty, scrollDeltaY: dy));
            host.Pump();
        }, warmupIterations: 4, measuredIterations: 10);
    }

    // Must-Fail #2
    [Fact]
    public async Task LaneCW3a_Select_MultiSelect_And_Virtualization_10k()
    {
        SelectOption[] options = new SelectOption[10_000];
        for (int i = 0; i < options.Length; i++)
        {
            options[i] = new SelectOption($"v-{i:D5}", $"Option #{i + 1}", Description: $"Desc {i}");
        }

        using RaviaTestHost<MultiSelect10kScene> host = RaviaTestHost.Create(
            new MultiSelect10kScene(options),
            new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 768f });
        _ = host.PumpAndSettle();

        // Open 10,000-option multi-select popover and verify O(visible) arena node count (< 200 on frame 1!).
        await host.TapAsync(UiTarget.ByKey("ms-select"));
        host.Pump();
        Assert.True(host.Root.SelectRef!.IsOpen);
        Assert.True(host.Arena.NodeCount < 200, $"Expected < 200 arena nodes on frame 1 for 10k Select, got {host.Arena.NodeCount}.");
        _ = host.PumpAndSettle();
        Assert.True(host.Arena.NodeCount < 200, $"Expected < 200 arena nodes after settle for 10k Select, got {host.Arena.NodeCount}.");

        // Toggle 4 options without closing the popover -> trigger renders MaxVisibleChips (2) + "+2" overflow pill!
        await host.TapAsync(UiTarget.ByAriaLabel("Option #1"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.SelectRef.IsOpen);

        await host.TapAsync(UiTarget.ByAriaLabel("Option #2"));
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByAriaLabel("Option #3"));
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByAriaLabel("Option #4"));
        _ = host.PumpAndSettle();

        Assert.True(host.Root.SelectRef.IsOpen);
        Assert.Equal(4, host.Root.SelectedValues.Count);

        // Exercise MoveHighlight across 10k options via PageDown / End / Home and verify the virtualized
        // window actually advances to render Option #10000 (not an empty spacer below initial overscan).
        await host.SendKeyAsync(KeyCode.PageDown);
        await host.SendKeyAsync(KeyCode.End);
        _ = host.PumpAndSettle();
        Assert.Equal(9_999, host.Root.SelectRef.HighlightedIndex);
        Assert.NotNull(await host.FindByTextAsync("Option #10000"));

        await host.SendKeyAsync(KeyCode.Home);
        _ = host.PumpAndSettle();
        Assert.Equal(0, host.Root.SelectRef.HighlightedIndex);
        Assert.NotNull(await host.FindByTextAsync("Option #1"));

        // Close popover -> trigger renders MaxVisibleChips (2) + "+2" overflow pill cleanly!
        await host.SendKeyAsync(KeyCode.Escape);
        _ = host.PumpAndSettle();
        Assert.False(host.Root.SelectRef.IsOpen);
        Assert.NotNull(await host.FindByTextAsync("+2"));

        await host.TapAsync(UiTarget.ByAriaLabel("Clear selection"));
        _ = host.PumpAndSettle();
        Assert.Empty(host.Root.SelectedValues);

        // Compact adaptive bottom sheet: buffered multi-select toggles committed via "Done" and cleared via "Clear All".
        await host.SetViewportAsync(390f, 844f, modality: InputModality.Touch);
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByKey("ms-select"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.Overlays.HasOpenModal);
        Assert.True(host.Arena.NodeCount < 250, $"Compact 10k SelectSheetModal must virtualize (< 250 nodes), got {host.Arena.NodeCount}.");

        await host.TapAsync(UiTarget.ByAriaLabel("Option #1"));
        await host.TapAsync(UiTarget.ByAriaLabel("Option #2"));
        _ = host.PumpAndSettle();
        Assert.Empty(host.Root.SelectedValues); // Buffered until Done!

        await host.TapAsync(UiTarget.ByText("Done"));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.Overlays.HasOpenModal);
        Assert.Equal(2, host.Root.SelectedValues.Count);
    }

    // Must-Fail #3
    [Fact]
    public async Task LaneCW3a_Autocomplete_FocusPreserved_And_AsyncSupersession()
    {
        var tcsFirst = new TaskCompletionSource<IReadOnlyList<ValueCity>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tcsSecond = new TaskCompletionSource<IReadOnlyList<ValueCity>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tcsUnmount = new TaskCompletionSource<IReadOnlyList<ValueCity>>(TaskCreationOptions.RunContinuationsAsynchronously);
        int providerCalls = 0;
        CancellationToken firstCt = default;
        CancellationToken unmountCt = default;

        Func<string, CancellationToken, ValueTask<IReadOnlyList<ValueCity>>> provider = (query, ct) =>
        {
            int call = ++providerCalls;
            if (call == 1)
            {
                firstCt = ct;
                return new ValueTask<IReadOnlyList<ValueCity>>(tcsFirst.Task);
            }

            if (call == 2)
            {
                return new ValueTask<IReadOnlyList<ValueCity>>(tcsSecond.Task);
            }

            unmountCt = ct;
            return new ValueTask<IReadOnlyList<ValueCity>>(tcsUnmount.Task);
        };

        using RaviaTestHost<AutocompleteAndSearchScene> host = RaviaTestHost.Create(
            new AutocompleteAndSearchScene(provider),
            new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 768f });
        _ = host.PumpAndSettle();

        // Focus Autocomplete inline <TextInput> -> opens trapFocus:false popup & starts async call #1 (Spinner spins while loading).
        await host.TapAsync(UiTarget.ByKey("ac-input"));
        host.Pump();
        host.Pump();
        Assert.True(host.Root.AutocompleteRef!.IsOpen);
        Assert.True(host.Root.AutocompleteRef.IsLoading);

        // Focus MUST remain on the inline <TextInput> while <Spinner> popup is open!
        UiElementRef? acEl = await host.FindByKeyAsync("ac-input");
        Assert.NotNull(acEl);
        uint acCompId = host.Arena.ActiveNodes[(int)acEl.NodeIndex].ComponentId;
        uint acStableKey = host.Arena.ActiveNodes[(int)acEl.NodeIndex].StableKey;
        Assert.Equal(acCompId, host.Scene.Interaction.FocusedComponentId);
        Assert.Equal(acStableKey, host.Scene.Interaction.FocusedStableKey);

        // Type another character 'r' -> supersedes call #1 (cancels firstCt), starts call #2, keeps focus!
        _ = host.Controller.HandleTextInput("kr"u8);
        host.Pump();
        host.Pump();
        Assert.True(firstCt.IsCancellationRequested);
        Assert.Equal(acCompId, host.Scene.Interaction.FocusedComponentId);
        Assert.Equal(acStableKey, host.Scene.Interaction.FocusedStableKey);

        // Complete call #2 first, then resolve stale call #1 -> stale result MUST be discarded!
        tcsSecond.SetResult([new ValueCity(2, "Krakow", "Poland")]);
        await Task.Yield();
        _ = host.PumpAndSettle();
        Assert.False(host.Root.AutocompleteRef.IsLoading);
        Assert.NotNull(await host.FindByTextAsync("Krakow"));

        tcsFirst.SetResult([new ValueCity(99, "StaleCity", "Nowhere")]);
        await Task.Yield();
        _ = host.PumpAndSettle();
        Assert.Null(await host.FindByTextAsync("StaleCity"));
        Assert.NotNull(await host.FindByTextAsync("Krakow"));

        // Click suggestion -> commits value and closes popup.
        await host.TapAsync(UiTarget.ByAriaLabel("Krakow"));
        _ = host.PumpAndSettle();
        Assert.Equal("Krakow", host.Root.SelectedCity.Name);
        Assert.False(host.Root.AutocompleteRef.IsOpen);

        // Trigger a 3rd in-flight request, then unmount Autocomplete -> in-flight token MUST cancel!
        await host.TapAsync(UiTarget.ByKey("ac-input"));
        _ = host.Controller.HandleTextInput("z"u8);
        host.Pump();
        host.Root.MountAutocomplete = false;
        host.Root.MarkDirty();
        _ = host.PumpAndSettle();
        Assert.True(unmountCt.IsCancellationRequested);

        // SearchBar debounce cancellation on Submit and on Clear.
        await host.TapAsync(UiTarget.ByKey("sb-input"));
        _ = host.Controller.HandleTextInput("ravia"u8);
        _ = host.PumpAndSettle();
        Assert.Empty(host.Root.SearchCommits); // Still debouncing (5000ms)!

        // Explicit Submit cancels debounce and invokes OnSearch immediately.
        await host.SendKeyAsync(KeyCode.Enter);
        _ = host.PumpAndSettle();
        Assert.Single(host.Root.SearchCommits);
        Assert.Equal("ravia", host.Root.SearchCommits[0]);

        // Type more (starts new 5000ms debounce), then click Clear -> cancels debounce and fires OnClear + OnSearch("").
        _ = host.Controller.HandleTextInput("2"u8);
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByAriaLabel("Clear search"));
        _ = host.PumpAndSettle();
        Assert.Equal(1, host.Root.ClearCount);
        Assert.Equal(2, host.Root.SearchCommits.Count);
        Assert.Equal(string.Empty, host.Root.SearchCommits[1]);
    }

    // Must-Fail #4
    [Fact]
    public async Task LaneCW3a_ComboBox_ValueType_And_TagInput_BackspacePaste()
    {
        using RaviaTestHost<ComboBoxAndChipsScene> host = RaviaTestHost.Create(
            new ComboBoxAndChipsScene(),
            new RaviaTestHostOptions { LogicalWidth = 1024f, LogicalHeight = 768f });
        _ = host.PumpAndSettle();

        // ComboBox<ValueCity> with non-nullable value type where default(ValueCity) = (0, null, null) vs HasValue = true!
        Assert.True(host.Root.HasComboValue);
        await host.TapAsync(UiTarget.ByKey("cb-trigger"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.ComboBoxRef!.IsOpen);

        // Select second value-type item (custom ItemTemplate renders "Tokyo · JP").
        await host.TapAsync(UiTarget.ByAriaLabel("Tokyo"));
        _ = host.PumpAndSettle();
        Assert.Equal(2, host.Root.ComboValue.Code);
        Assert.False(host.Root.ComboBoxRef.IsOpen);

        // Click sibling Clear button -> invokes OnClear + ValueChanged(default).
        await host.TapAsync(UiTarget.ByAriaLabel("Clear selection"));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.HasComboValue);
        Assert.Equal(default, host.Root.ComboValue);

        // FilterChip toggle & Chip removable action.
        Assert.False(host.Root.FilterSelected);
        await host.TapAsync(UiTarget.ByKey("fc-open"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.FilterSelected);

        await host.TapAsync(UiTarget.ByAriaLabel("Remove chip"));
        _ = host.PumpAndSettle();
        Assert.Equal(1, host.Root.ChipRemovedCount);

        // TagInput: paste/type "alpha, beta, alpha, gamma, delta" with AllowDuplicates=false and MaxTags=3 -> ["alpha", "beta", "gamma"]!
        await host.TapAsync(UiTarget.ByKey("ti-input"));
        _ = host.Controller.HandleTextInput("alpha, beta, alpha, gamma, delta"u8);
        _ = host.PumpAndSettle();
        Assert.Equal(["alpha", "beta", "gamma"], host.Root.Tags);

        // Remove middle tag so we have ["alpha", "gamma"] and room for draft typing.
        await host.TapAsync(UiTarget.ByAriaLabel("beta"));
        _ = host.PumpAndSettle();
        Assert.Equal(["alpha", "gamma"], host.Root.Tags);

        // Type single character 'x' -> first Backspace deletes ONLY 'x' (does NOT pop "gamma"!).
        await host.TapAsync(UiTarget.ByKey("ti-input"));
        _ = host.Controller.HandleTextInput("x"u8);
        _ = host.PumpAndSettle();
        Assert.Equal(["alpha", "gamma"], host.Root.Tags);

        await host.SendKeyAsync(KeyCode.Backspace);
        _ = host.PumpAndSettle();
        Assert.Equal(["alpha", "gamma"], host.Root.Tags);

        // Second Backspace on now-empty input pops last chip ("gamma")!
        await host.SendKeyAsync(KeyCode.Backspace);
        _ = host.PumpAndSettle();
        Assert.Equal(["alpha"], host.Root.Tags);

        // Enter commits typed draft.
        _ = host.Controller.HandleTextInput("omega"u8);
        await host.SendKeyAsync(KeyCode.Enter);
        _ = host.PumpAndSettle();
        Assert.Equal(["alpha", "omega"], host.Root.Tags);
    }

    [Fact]
    public async Task LaneCW3a_CompactSheets_TagSuggestions_And_SyncAutocomplete()
    {
        // Compact sheet flows for Autocomplete<T> (sync) and ComboBox<T>, plus TagInput Suggestions popup.
        using RaviaTestHost<CompactPickersAndSuggestionsScene> host = RaviaTestHost.Create(
            new CompactPickersAndSuggestionsScene(),
            new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = InputModality.Touch });
        _ = host.PumpAndSettle();

        // ComboBox Compact sheet -> select item -> confirm.
        await host.TapAsync(UiTarget.ByKey("compact-cb"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.Overlays.HasOpenModal);
        await host.TapAsync(UiTarget.ByAriaLabel("Oslo"));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.Overlays.HasOpenModal);
        Assert.Equal("Oslo", host.Root.ComboVal.Name);

        // Autocomplete Compact sheet -> select item -> confirm.
        await host.TapAsync(UiTarget.ByKey("compact-ac"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.Overlays.HasOpenModal);
        await host.TapAsync(UiTarget.ByAriaLabel("Tokyo"));
        _ = host.PumpAndSettle();
        Assert.False(host.Root.Overlays.HasOpenModal);
        Assert.Equal("Tokyo", host.Root.AutoVal.Name);

        // Switch to desktop and test sync Autocomplete local filtering + TagInput suggestions popup.
        await host.SetViewportAsync(1024f, 768f, modality: InputModality.Pointer);
        _ = host.PumpAndSettle();

        await host.TapAsync(UiTarget.ByKey("compact-ti"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.TagInputRef!.IsSuggestionsOpen);
        await host.TapAsync(UiTarget.ByAriaLabel("virtualized"));
        _ = host.PumpAndSettle();
        Assert.Contains("virtualized", host.Root.Tags);

        // FilteredIndexBuffer direct edge checks (long UTF-8 query, BinarySearch miss, Clear).
        var buf = new FilteredIndexBuffer(4, 8);
        string[] list = ["a", "b", "c"];
        buf.FillSequential(list, 3, "0123456789abcdef"u8);
        Assert.False(buf.IsStale(list, 3, "0123456789abcdef"u8));
        Assert.Equal(2, buf.IndexOfSource(2));
        Assert.Equal(-1, buf.IndexOfSource(99));
        buf.Clear();
        Assert.Equal(0, buf.Count);
    }

    private sealed class CompactPickersAndSuggestionsScene : RaviaComponent
    {
        private static readonly ValueCity[] s_cities = [new(1, "Krakow", "PL"), new(2, "Tokyo", "JP"), new(3, "Oslo", "NO")];
        private static readonly string[] s_sugg = ["gpu", "virtualized", "taffy"];
        private static readonly Func<ValueCity, string> s_name = static c => c.Name;
        private static readonly Func<ValueCity, string?> s_region = static c => c.Region;
        private static readonly RenderFragmentDelegate s_body = static (o, ref b, id, _) => ((CompactPickersAndSuggestionsScene)o).RenderBody(ref b, id);
        private static readonly RaviaCallbackDelegate<ValueCity> s_onCb = static (o, v) => { ((CompactPickersAndSuggestionsScene)o).ComboVal = v; ((CompactPickersAndSuggestionsScene)o).StateHasChanged(); };
        private static readonly RaviaCallbackDelegate<ValueCity> s_onAc = static (o, v) => { ((CompactPickersAndSuggestionsScene)o).AutoVal = v; ((CompactPickersAndSuggestionsScene)o).StateHasChanged(); };
        private static readonly RaviaCallbackDelegate<IReadOnlyList<string>> s_onTi = static (o, v) => { ((CompactPickersAndSuggestionsScene)o).Tags = v; ((CompactPickersAndSuggestionsScene)o).StateHasChanged(); };

        public OverlayController Overlays { get; } = new();
        public ValueCity ComboVal { get; set; }
        public ValueCity AutoVal { get; set; }
        public IReadOnlyList<string> Tags { get; set; } = Array.Empty<string>();
        public TagInput? TagInputRef { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out OverlayHost? ov, out ComponentId ovId))
            {
                ov = new OverlayHost();
                ovId = b.MountChild(selfId, 1u, 0u, ov);
            }

            ov.Controller = Overlays;
            ov.ChildContent = new RenderFragment(this, selfId, s_body);
            b.RenderChild(ov, ovId, paramsChanged: true, forceRender: true);
        }

        private void RenderBody(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 10f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 2u, 0u, out ComboBox<ValueCity>? cb, out ComponentId cbId))
            {
                cb = new ComboBox<ValueCity>();
                cbId = b.MountChild(selfId, 2u, 0u, cb);
            }

            cb.Items = s_cities;
            cb.Value = ComboVal;
            cb.ValueChanged = new RaviaCallback<ValueCity>(this, s_onCb);
            cb.ItemTextSelector = s_name;
            cb.ItemDescriptionSelector = s_region;
            cb.Searchable = true;
            cb.Clearable = true;
            cb.TestId = "compact-cb";
            b.RenderChild(cb, cbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out Autocomplete<ValueCity>? ac, out ComponentId acId))
            {
                ac = new Autocomplete<ValueCity>();
                acId = b.MountChild(selfId, 3u, 0u, ac);
            }

            ac.Items = s_cities;
            ac.Value = AutoVal;
            ac.ValueChanged = new RaviaCallback<ValueCity>(this, s_onAc);
            ac.ItemTextSelector = s_name;
            ac.ItemDescriptionSelector = s_region;
            ac.Clearable = true;
            ac.TestId = "compact-ac";
            b.RenderChild(ac, acId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 0u, out TagInput? ti, out ComponentId tiId))
            {
                ti = new TagInput();
                tiId = b.MountChild(selfId, 4u, 0u, ti);
            }

            TagInputRef = ti;
            ti.Tags = Tags;
            ti.TagsChanged = new RaviaCallback<IReadOnlyList<string>>(this, s_onTi);
            ti.Suggestions = s_sugg;
            ti.TestId = "compact-ti";
            b.RenderChild(ti, tiId, paramsChanged: true);

            b.CloseBox();
        }
    }

    private sealed class ZeroGcAllControlsScene : RaviaComponent
    {
        private static readonly SelectOption[] s_options = BuildSelectOptions(2_000);
        private static readonly ValueCity[] s_cities = [new(1, "Krakow", "PL"), new(2, "Tokyo", "JP"), new(3, "Oslo", "NO")];
        private static readonly RaviaMenuItem[] s_menu =
        [
            new("a", "Action A", RaviaIcon.Star),
            new("sub", "More", RaviaIcon.Share) { SubItems = [new("b", "Nested B", RaviaIcon.File)] },
        ];
        private static readonly string[] s_tags = ["gpu", "aot"];
        private static readonly string[] s_selectedVals = ["opt-0000"];
        private static readonly string[] s_expandedTree = ["root-0"];
        private static readonly SimpleTreeNode[] s_tree = BuildTree(500);
        private static readonly Func<ValueCity, string> s_cityName = static c => c.Name;
        private static readonly Func<SimpleTreeNode, IReadOnlyList<SimpleTreeNode>?> s_treeKids = static n => n.Children;
        private static readonly Func<SimpleTreeNode, string> s_treeKey = static n => n.Key;
        private static readonly Func<SimpleTreeNode, string> s_treeName = static n => n.Name;

        private static readonly RenderFragmentDelegate s_accBody = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in s, "Section body"u8);
        };

        private static readonly RenderFragmentDelegate s_accChildren = static (owner, ref b, ownerId, _) =>
        {
            if (!b.TryGetChild(ownerId, 90u, 0u, out AccordionItem? ai, out ComponentId aiId))
            {
                ai = new AccordionItem { Key = "k1", Header = "Section 1" };
                aiId = b.MountChild(ownerId, 90u, 0u, ai);
            }

            ai.ChildContent = new RenderFragment(owner, ownerId, s_accBody);
            b.RenderChild(ai, aiId, paramsChanged: false);
        };

        private static readonly RenderFragmentDelegate s_menuTrigger = static (_, ref b, _, _) =>
        {
            Style s = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in s, "Menu"u8);
        };

        public Select? SelectRef { get; private set; }
        public Menu? MenuRef { get; private set; }
        public bool MenuOpen { get; set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 1u, 0u, out SearchBar? sb, out ComponentId sbId))
            {
                sb = new SearchBar { Placeholder = "Find..." };
                sbId = b.MountChild(selfId, 1u, 0u, sb);
            }

            b.RenderChild(sb, sbId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 2u, 0u, out Autocomplete<ValueCity>? ac, out ComponentId acId))
            {
                ac = new Autocomplete<ValueCity> { Items = s_cities, ItemTextSelector = s_cityName };
                acId = b.MountChild(selfId, 2u, 0u, ac);
            }

            b.RenderChild(ac, acId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out ComboBox<ValueCity>? cb, out ComponentId cbId))
            {
                cb = new ComboBox<ValueCity> { Items = s_cities, ItemTextSelector = s_cityName, Value = s_cities[0], HasValue = true };
                cbId = b.MountChild(selfId, 3u, 0u, cb);
            }

            b.RenderChild(cb, cbId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 4u, 0u, out Select? sel, out ComponentId selId))
            {
                sel = new Select { Options = s_options, MultiSelect = true, SelectedValues = s_selectedVals, TestId = "zgc-select" };
                selId = b.MountChild(selfId, 4u, 0u, sel);
            }

            SelectRef = sel;
            b.RenderChild(sel, selId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 5u, 0u, out Chip? chip, out ComponentId chipId))
            {
                chip = new Chip { Label = "Chip", Removable = true };
                chipId = b.MountChild(selfId, 5u, 0u, chip);
            }

            b.RenderChild(chip, chipId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 6u, 0u, out FilterChip? fc, out ComponentId fcId))
            {
                fc = new FilterChip { Label = "Filter", Selected = true };
                fcId = b.MountChild(selfId, 6u, 0u, fc);
            }

            b.RenderChild(fc, fcId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 7u, 0u, out TagInput? ti, out ComponentId tiId))
            {
                ti = new TagInput { Tags = s_tags };
                tiId = b.MountChild(selfId, 7u, 0u, ti);
            }

            b.RenderChild(ti, tiId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 8u, 0u, out Accordion? acc, out ComponentId accId))
            {
                acc = new Accordion { ExpandedKey = "k1", ChildContent = new RenderFragment(this, selfId, s_accChildren) };
                accId = b.MountChild(selfId, 8u, 0u, acc);
            }

            b.RenderChild(acc, accId, paramsChanged: false, forceRender: true);

            if (!b.TryGetChild(selfId, 9u, 0u, out TreeView<SimpleTreeNode>? tv, out ComponentId tvId))
            {
                tv = new TreeView<SimpleTreeNode>
                {
                    Items = s_tree,
                    ChildrenSelector = s_treeKids,
                    KeySelector = s_treeKey,
                    ItemTextSelector = s_treeName,
                    ExpandedKeys = s_expandedTree,
                    TestId = "zgc-tree",
                    Style = StyleOverride.Empty.WithHeight(Dimension.Px(200f)),
                };
                tvId = b.MountChild(selfId, 9u, 0u, tv);
            }

            b.RenderChild(tv, tvId, paramsChanged: false, forceRender: true);

            bool menuParamsChanged = false;
            if (!b.TryGetChild(selfId, 10u, 0u, out Menu? menu, out ComponentId menuId))
            {
                menu = new Menu { IsOpen = MenuOpen, Items = s_menu, Trigger = new RenderFragment(this, selfId, s_menuTrigger) };
                menuId = b.MountChild(selfId, 10u, 0u, menu);
                menuParamsChanged = true;
            }
            else if (menu.IsOpen != MenuOpen)
            {
                menu.IsOpen = MenuOpen;
                menuParamsChanged = true;
            }

            MenuRef = menu;
            b.RenderChild(menu, menuId, paramsChanged: menuParamsChanged, forceRender: true);

            if (!b.TryGetChild(selfId, 11u, 0u, out NavigationDrawer? drawer, out ComponentId drawerId))
            {
                drawer = new NavigationDrawer { IsOpen = false };
                drawerId = b.MountChild(selfId, 11u, 0u, drawer);
            }

            b.RenderChild(drawer, drawerId, paramsChanged: false, forceRender: true);

            b.CloseBox();
        }

        private static SelectOption[] BuildSelectOptions(int n)
        {
            var arr = new SelectOption[n];
            for (int i = 0; i < n; i++) arr[i] = new SelectOption($"opt-{i:D4}", $"Item {i}");
            return arr;
        }

        private static SimpleTreeNode[] BuildTree(int n)
        {
            var kids = new SimpleTreeNode[n];
            for (int i = 0; i < n; i++) kids[i] = new SimpleTreeNode($"leaf-{i}", $"Leaf {i}", null);
            return [new SimpleTreeNode("root-0", "Root", kids)];
        }
    }

    private sealed class SimpleTreeNode(string key, string name, IReadOnlyList<SimpleTreeNode>? children)
    {
        public string Key { get; } = key;
        public string Name { get; } = name;
        public IReadOnlyList<SimpleTreeNode>? Children { get; } = children;
    }

    private sealed class MultiSelect10kScene : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_body = static (o, ref b, id, _) => ((MultiSelect10kScene)o).RenderBody(ref b, id);
        private static readonly RaviaCallbackDelegate<IReadOnlyList<string>> s_onVals = static (o, v) =>
        {
            var self = (MultiSelect10kScene)o;
            self.SelectedValues = v;
            self.StateHasChanged();
        };

        private readonly SelectOption[] _options;

        public MultiSelect10kScene(SelectOption[] options) => _options = options;

        public OverlayController Overlays { get; } = new();
        public IReadOnlyList<string> SelectedValues { get; set; } = Array.Empty<string>();
        public Select? SelectRef { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out OverlayHost? ov, out ComponentId ovId))
            {
                ov = new OverlayHost();
                ovId = b.MountChild(selfId, 1u, 0u, ov);
            }

            ov.Controller = Overlays;
            ov.ChildContent = new RenderFragment(this, selfId, s_body);
            b.RenderChild(ov, ovId, paramsChanged: true, forceRender: true);
        }

        private void RenderBody(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 2u, 0u, out Select? sel, out ComponentId selId))
            {
                sel = new Select();
                selId = b.MountChild(selfId, 2u, 0u, sel);
            }

            SelectRef = sel;
            sel.Options = _options;
            sel.MultiSelect = true;
            sel.Searchable = true;
            sel.Clearable = true;
            sel.MaxVisibleChips = 2;
            sel.SelectedValues = SelectedValues;
            sel.SelectedValuesChanged = new RaviaCallback<IReadOnlyList<string>>(this, s_onVals);
            sel.TestId = "ms-select";
            b.RenderChild(sel, selId, paramsChanged: true);
            b.CloseBox();
        }
    }

    private sealed class AutocompleteAndSearchScene : RaviaComponent
    {
        private static readonly Func<ValueCity, string> s_name = static c => c.Name;
        private static readonly RaviaCallbackDelegate<ValueCity> s_onCity = static (o, c) =>
        {
            var self = (AutocompleteAndSearchScene)o;
            self.SelectedCity = c;
            self.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate<string> s_onSearch = static (o, q) =>
            ((AutocompleteAndSearchScene)o).SearchCommits.Add(q);
        private static readonly RaviaCallbackDelegate s_onClear = static o =>
            ((AutocompleteAndSearchScene)o).ClearCount++;

        private readonly Func<string, CancellationToken, ValueTask<IReadOnlyList<ValueCity>>> _provider;

        public AutocompleteAndSearchScene(Func<string, CancellationToken, ValueTask<IReadOnlyList<ValueCity>>> provider)
            => _provider = provider;

        public bool MountAutocomplete { get; set; } = true;
        public ValueCity SelectedCity { get; set; }
        public List<string> SearchCommits { get; } = new();
        public int ClearCount { get; set; }
        public Autocomplete<ValueCity>? AutocompleteRef { get; private set; }

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (MountAutocomplete)
            {
                if (!b.TryGetChild(selfId, 1u, 0u, out Autocomplete<ValueCity>? ac, out ComponentId acId))
                {
                    ac = new Autocomplete<ValueCity>();
                    acId = b.MountChild(selfId, 1u, 0u, ac);
                }

                AutocompleteRef = ac;
                ac.ItemsProvider = _provider;
                ac.ItemTextSelector = s_name;
                ac.Value = SelectedCity;
                ac.ValueChanged = new RaviaCallback<ValueCity>(this, s_onCity);
                ac.TestId = "ac-input";
                b.RenderChild(ac, acId, paramsChanged: true);
            }

            if (!b.TryGetChild(selfId, 2u, 0u, out SearchBar? sb, out ComponentId sbId))
            {
                sb = new SearchBar();
                sbId = b.MountChild(selfId, 2u, 0u, sb);
            }

            sb.DebounceMs = 5000;
            sb.OnSearch = new RaviaCallback<string>(this, s_onSearch);
            sb.OnClear = new RaviaCallback(this, s_onClear);
            sb.TestId = "sb-input";
            b.RenderChild(sb, sbId, paramsChanged: true);

            b.CloseBox();
        }
    }

    private sealed class ComboBoxAndChipsScene : RaviaComponent
    {
        private static readonly ValueCity[] s_cities = [new(0, "DefaultCity", "EU"), new(2, "Tokyo", "JP"), new(3, "Oslo", "NO")];
        private static readonly Func<ValueCity, string> s_name = static c => c.Name;
        private static readonly RenderFragmentDelegate<ValueCity> s_template = static (object _, scoped ref FrameBuilder b, ComponentId _, uint _, in ValueCity city) =>
        {
            Style s = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
            _ = b.Text(in s, $"{city.Name} · {city.Region}");
        };
        private static readonly RaviaCallbackDelegate<ValueCity> s_onCombo = static (o, v) =>
        {
            var self = (ComboBoxAndChipsScene)o;
            self.ComboValue = v;
            self.HasComboValue = true;
            self.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate s_onClearCombo = static o =>
        {
            var self = (ComboBoxAndChipsScene)o;
            self.HasComboValue = false;
            self.ComboValue = default;
            self.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate<bool> s_onFilter = static (o, v) =>
        {
            var self = (ComboBoxAndChipsScene)o;
            self.FilterSelected = v;
            self.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate s_onChipRemove = static o =>
        {
            var self = (ComboBoxAndChipsScene)o;
            self.ChipRemovedCount++;
            self.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate<IReadOnlyList<string>> s_onTags = static (o, v) =>
        {
            var self = (ComboBoxAndChipsScene)o;
            self.Tags = v;
            self.StateHasChanged();
        };

        public ValueCity ComboValue { get; set; } = s_cities[0];
        public bool HasComboValue { get; set; } = true;
        public bool FilterSelected { get; set; }
        public int ChipRemovedCount { get; set; }
        public IReadOnlyList<string> Tags { get; set; } = Array.Empty<string>();
        public ComboBox<ValueCity>? ComboBoxRef { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 1u, 0u, out ComboBox<ValueCity>? cb, out ComponentId cbId))
            {
                cb = new ComboBox<ValueCity>();
                cbId = b.MountChild(selfId, 1u, 0u, cb);
            }

            ComboBoxRef = cb;
            cb.Items = s_cities;
            cb.Value = ComboValue;
            cb.HasValue = HasComboValue;
            cb.ValueChanged = new RaviaCallback<ValueCity>(this, s_onCombo);
            cb.Clearable = true;
            cb.OnClear = new RaviaCallback(this, s_onClearCombo);
            cb.ItemTextSelector = s_name;
            cb.ItemTemplate = new RenderFragment<ValueCity>(this, selfId, s_template);
            cb.Searchable = true;
            cb.TestId = "cb-trigger";
            b.RenderChild(cb, cbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 0u, out FilterChip? fc, out ComponentId fcId))
            {
                fc = new FilterChip();
                fcId = b.MountChild(selfId, 2u, 0u, fc);
            }

            fc.Label = "Open";
            fc.Selected = FilterSelected;
            fc.SelectedChanged = new RaviaCallback<bool>(this, s_onFilter);
            fc.TestId = "fc-open";
            b.RenderChild(fc, fcId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out Chip? chip, out ComponentId chipId))
            {
                chip = new Chip();
                chipId = b.MountChild(selfId, 3u, 0u, chip);
            }

            chip.Label = "Tag";
            chip.Removable = true;
            chip.OnRemove = new RaviaCallback(this, s_onChipRemove);
            b.RenderChild(chip, chipId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 0u, out TagInput? ti, out ComponentId tiId))
            {
                ti = new TagInput();
                tiId = b.MountChild(selfId, 4u, 0u, ti);
            }

            ti.Tags = Tags;
            ti.TagsChanged = new RaviaCallback<IReadOnlyList<string>>(this, s_onTags);
            ti.AllowDuplicates = false;
            ti.MaxTags = 3;
            ti.TestId = "ti-input";
            b.RenderChild(ti, tiId, paramsChanged: true);

            b.CloseBox();
        }
    }

    [Fact]
    public async Task LaneCW3a_AutocompleteAndComboBox_SyncKeyboardSheet_And_TagInputSuggestions()
    {
        // 1. Sync Autocomplete + Desktop ComboBox keyboard navigation, Clear button, and TagInput Suggestions dropdown.
        using RaviaTestHost<PickerKeyboardAndSuggestionsScene> desktopHost = RaviaTestHost.Create(
            new PickerKeyboardAndSuggestionsScene(),
            new RaviaTestHostOptions { LogicalWidth = 960f, LogicalHeight = 700f });
        _ = desktopHost.PumpAndSettle();

        // Sync Autocomplete: tap, type "wa", navigate Down/Up/PageDown/PageUp/Home/End/Escape, reopen & Enter, then Clear.
        await desktopHost.TapAsync(UiTarget.ByKey("sync-ac"));
        _ = desktopHost.PumpAndSettle();
        _ = desktopHost.Controller.HandleTextInput("wa"u8);
        _ = desktopHost.PumpAndSettle();
        Assert.True(desktopHost.Root.AcRef!.IsOpen);

        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Down, KeyModifiers.None);
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Up, KeyModifiers.None);
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.PageDown, KeyModifiers.None);
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.PageUp, KeyModifiers.None);
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.End, KeyModifiers.None);
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Home, KeyModifiers.None);
        _ = desktopHost.PumpAndSettle();
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = desktopHost.PumpAndSettle();
        Assert.False(desktopHost.Root.AcRef.IsOpen);

        // Reopen with Down, commit with Enter, then click Clear button.
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Down, KeyModifiers.None);
        _ = desktopHost.PumpAndSettle();
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Enter, KeyModifiers.None);
        _ = desktopHost.PumpAndSettle();
        Assert.True(desktopHost.Root.AcHasValue);
        await desktopHost.TapAsync(UiTarget.ByAriaLabel("Clear autocomplete"));
        _ = desktopHost.PumpAndSettle();
        Assert.True(desktopHost.Root.AcClearCount >= 1);

        // Type non-matching query to exercise empty-state rendering.
        await desktopHost.TapAsync(UiTarget.ByKey("sync-ac"));
        _ = desktopHost.PumpAndSettle();
        _ = desktopHost.Controller.HandleTextInput("zzzz"u8);
        _ = desktopHost.PumpAndSettle();
        Assert.NotNull(await desktopHost.FindByTextAsync("Nothing found"));
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = desktopHost.PumpAndSettle();

        // Desktop ComboBox: open, keyboard nav Down/Up/PageDown/PageUp/End/Home/Escape, reopen + Enter + Clear.
        await desktopHost.TapAsync(UiTarget.ByKey("sync-cb"));
        _ = desktopHost.PumpAndSettle();
        Assert.True(desktopHost.Root.CbRef!.IsOpen);
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Down, KeyModifiers.None);
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Up, KeyModifiers.None);
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.PageDown, KeyModifiers.None);
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.PageUp, KeyModifiers.None);
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.End, KeyModifiers.None);
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Home, KeyModifiers.None);
        _ = desktopHost.PumpAndSettle();
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = desktopHost.PumpAndSettle();
        Assert.False(desktopHost.Root.CbRef.IsOpen);

        await desktopHost.TapAsync(UiTarget.ByKey("sync-cb"));
        _ = desktopHost.PumpAndSettle();
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Down, KeyModifiers.None);
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Enter, KeyModifiers.None);
        _ = desktopHost.PumpAndSettle();
        Assert.True(desktopHost.Root.CbHasValue);
        await desktopHost.TapAsync(UiTarget.ByAriaLabel("Clear selection"));
        _ = desktopHost.PumpAndSettle();
        Assert.True(desktopHost.Root.CbClearCount >= 1);

        // TagInput with Suggestions dropdown: tap, navigate Down/Up/Enter, duplicate ignored, Backspace deletes last.
        await desktopHost.TapAsync(UiTarget.ByKey("sugg-tags"));
        _ = desktopHost.PumpAndSettle();
        _ = desktopHost.Controller.HandleTextInput("al"u8);
        _ = desktopHost.PumpAndSettle();
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Down, KeyModifiers.None);
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Up, KeyModifiers.None);
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Enter, KeyModifiers.None);
        _ = desktopHost.PumpAndSettle();
        Assert.Contains("alpha", desktopHost.Root.Tags);

        // Backspace on empty input removes last tag.
        _ = desktopHost.Controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
        _ = desktopHost.PumpAndSettle();
        Assert.DoesNotContain("alpha", desktopHost.Root.Tags);

        // 2. Compact Touch Sheet mode for Autocomplete (async ItemsProvider) and ComboBox inside OverlayHost.
        using RaviaTestHost<CompactPickerSheetsScene> sheetHost = RaviaTestHost.Create(
            new CompactPickerSheetsScene(),
            new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = InputModality.Touch });
        _ = sheetHost.PumpAndSettle();

        // Open Autocomplete async sheet, wait for async provider, select item, reopen & clear.
        await sheetHost.TapAsync(UiTarget.ByKey("sheet-ac"));
        sheetHost.Pump();
        sheetHost.Pump();
        await Task.Delay(50);
        _ = sheetHost.PumpAndSettle();
        await sheetHost.TapAsync(UiTarget.ByText("Warsaw"));
        _ = sheetHost.PumpAndSettle();
        Assert.Equal("Warsaw", sheetHost.Root.AcValue.Name);

        await sheetHost.TapAsync(UiTarget.ByKey("sheet-ac"));
        sheetHost.Pump();
        sheetHost.Pump();
        await Task.Delay(50);
        _ = sheetHost.PumpAndSettle();
        await sheetHost.TapAsync(UiTarget.ByText("Clear Selection"));
        _ = sheetHost.PumpAndSettle();
        Assert.True(sheetHost.Root.AcCleared);

        // Open ComboBox sheet, select item, reopen & clear.
        await sheetHost.TapAsync(UiTarget.ByKey("sheet-cb"));
        _ = sheetHost.PumpAndSettle();
        await sheetHost.TapAsync(UiTarget.ByText("Krakow"));
        _ = sheetHost.PumpAndSettle();
        Assert.Equal("Krakow", sheetHost.Root.CbValue.Name);

        await sheetHost.TapAsync(UiTarget.ByKey("sheet-cb"));
        _ = sheetHost.PumpAndSettle();
        await sheetHost.TapAsync(UiTarget.ByText("Clear Selection"));
        _ = sheetHost.PumpAndSettle();
        Assert.True(sheetHost.Root.CbCleared);
    }

    private sealed class PickerKeyboardAndSuggestionsScene : RaviaComponent
    {
        private static readonly ValueCity[] s_cities =
        [
            new(1, "Warsaw", "Poland"),
            new(2, "Washington", "USA"),
            new(3, "Krakow", "Poland"),
            new(4, "Gdansk", "Poland"),
            new(5, "Wroclaw", "Poland"),
            new(6, "Poznan", "Poland"),
            new(7, "Lodz", "Poland"),
            new(8, "Szczecin", "Poland"),
            new(9, "Lublin", "Poland"),
            new(10, "Katowice", "Poland"),
        ];
        private static readonly string[] s_suggestions = ["alpha", "alpine", "beta", "gamma"];
        private static readonly Func<ValueCity, string> s_name = static c => c.Name;
        private static readonly Func<ValueCity, string?> s_desc = static c => c.Region;
        private static readonly RaviaCallbackDelegate<ValueCity> s_onAc = static (o, v) =>
        {
            var s = (PickerKeyboardAndSuggestionsScene)o;
            s.AcValue = v;
            s.AcHasValue = true;
            s.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate s_onAcClear = static o =>
        {
            var s = (PickerKeyboardAndSuggestionsScene)o;
            s.AcHasValue = false;
            s.AcClearCount++;
            s.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate<ValueCity> s_onCb = static (o, v) =>
        {
            var s = (PickerKeyboardAndSuggestionsScene)o;
            s.CbValue = v;
            s.CbHasValue = true;
            s.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate s_onCbClear = static o =>
        {
            var s = (PickerKeyboardAndSuggestionsScene)o;
            s.CbHasValue = false;
            s.CbClearCount++;
            s.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate<IReadOnlyList<string>> s_onTags = static (o, v) =>
        {
            var s = (PickerKeyboardAndSuggestionsScene)o;
            s.Tags = v;
            s.StateHasChanged();
        };

        public Autocomplete<ValueCity>? AcRef;
        public ComboBox<ValueCity>? CbRef;
        public ValueCity AcValue;
        public bool AcHasValue;
        public int AcClearCount;
        public ValueCity CbValue;
        public bool CbHasValue;
        public int CbClearCount;
        public IReadOnlyList<string> Tags { get; set; } = ["seed"];

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 14f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 1u, 0u, out Autocomplete<ValueCity>? ac, out ComponentId acId))
            {
                ac = new Autocomplete<ValueCity>();
                acId = b.MountChild(selfId, 1u, 0u, ac);
            }

            AcRef = ac;
            ac.Items = s_cities;
            ac.ItemTextSelector = s_name;
            ac.ItemDescriptionSelector = s_desc;
            ac.Value = AcValue;
            ac.HasValue = AcHasValue;
            ac.ValueChanged = new RaviaCallback<ValueCity>(this, s_onAc);
            ac.Clearable = true;
            ac.OnClear = new RaviaCallback(this, s_onAcClear);
            ac.EmptyText = "Nothing found";
            ac.AriaLabel = "Sync city search";
            ac.TestId = "sync-ac";
            b.RenderChild(ac, acId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 0u, out ComboBox<ValueCity>? cb, out ComponentId cbId))
            {
                cb = new ComboBox<ValueCity>();
                cbId = b.MountChild(selfId, 2u, 0u, cb);
            }

            CbRef = cb;
            cb.Items = s_cities;
            cb.ItemTextSelector = s_name;
            cb.ItemDescriptionSelector = s_desc;
            cb.Value = CbValue;
            cb.HasValue = CbHasValue;
            cb.ValueChanged = new RaviaCallback<ValueCity>(this, s_onCb);
            cb.Clearable = true;
            cb.OnClear = new RaviaCallback(this, s_onCbClear);
            cb.Searchable = true;
            cb.AriaLabel = "Sync city combo";
            cb.TestId = "sync-cb";
            b.RenderChild(cb, cbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out TagInput? ti, out ComponentId tiId))
            {
                ti = new TagInput();
                tiId = b.MountChild(selfId, 3u, 0u, ti);
            }

            ti.Tags = Tags;
            ti.TagsChanged = new RaviaCallback<IReadOnlyList<string>>(this, s_onTags);
            ti.Suggestions = s_suggestions;
            ti.AllowDuplicates = false;
            ti.MaxTags = 4;
            ti.TestId = "sugg-tags";
            b.RenderChild(ti, tiId, paramsChanged: true);

            b.CloseBox();
        }
    }

    private sealed class CompactPickerSheetsScene : RaviaComponent
    {
        private static readonly ValueCity[] s_cities =
        [
            new(1, "Warsaw", "Poland"),
            new(2, "Krakow", "Poland"),
            new(3, "Gdansk", "Poland"),
        ];
        private static readonly Func<ValueCity, string> s_name = static c => c.Name;
        private static readonly Func<ValueCity, string?> s_desc = static c => c.Region;
        private static readonly Func<string, CancellationToken, ValueTask<IReadOnlyList<ValueCity>>> s_provider =
            static async (q, ct) =>
            {
                await Task.Delay(5, ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(q)) return s_cities;
                var list = new List<ValueCity>();
                foreach (ValueCity c in s_cities)
                {
                    if (c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) list.Add(c);
                }

                return list;
            };
        private static readonly RenderFragmentDelegate s_body = static (o, ref b, id, _) => ((CompactPickerSheetsScene)o).RenderInner(ref b, id);
        private static readonly RaviaCallbackDelegate<ValueCity> s_onAc = static (o, v) =>
        {
            var s = (CompactPickerSheetsScene)o;
            s.AcValue = v;
            s.AcHasValue = true;
            s.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate s_onAcClear = static o =>
        {
            var s = (CompactPickerSheetsScene)o;
            s.AcHasValue = false;
            s.AcCleared = true;
            s.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate<ValueCity> s_onCb = static (o, v) =>
        {
            var s = (CompactPickerSheetsScene)o;
            s.CbValue = v;
            s.CbHasValue = true;
            s.StateHasChanged();
        };
        private static readonly RaviaCallbackDelegate s_onCbClear = static o =>
        {
            var s = (CompactPickerSheetsScene)o;
            s.CbHasValue = false;
            s.CbCleared = true;
            s.StateHasChanged();
        };

        private readonly OverlayController _overlayController = new();

        public ValueCity AcValue;
        public bool AcHasValue;
        public bool AcCleared;
        public ValueCity CbValue;
        public bool CbHasValue;
        public bool CbCleared;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out OverlayHost? oh, out ComponentId ohId))
            {
                oh = new OverlayHost();
                ohId = b.MountChild(selfId, 1u, 0u, oh);
            }

            oh.Controller = _overlayController;
            oh.ChildContent = new RenderFragment(this, selfId, s_body);
            b.RenderChild(oh, ohId, paramsChanged: true);
        }

        private void RenderInner(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 16f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 2u, 0u, out Autocomplete<ValueCity>? ac, out ComponentId acId))
            {
                ac = new Autocomplete<ValueCity>();
                acId = b.MountChild(selfId, 2u, 0u, ac);
            }

            ac.ItemsProvider = s_provider;
            ac.DebounceMs = 5;
            ac.ItemTextSelector = s_name;
            ac.ItemDescriptionSelector = s_desc;
            ac.Value = AcValue;
            ac.HasValue = AcHasValue;
            ac.ValueChanged = new RaviaCallback<ValueCity>(this, s_onAc);
            ac.Clearable = true;
            ac.OnClear = new RaviaCallback(this, s_onAcClear);
            ac.SheetTitle = "Pick City";
            ac.TestId = "sheet-ac";
            b.RenderChild(ac, acId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out ComboBox<ValueCity>? cb, out ComponentId cbId))
            {
                cb = new ComboBox<ValueCity>();
                cbId = b.MountChild(selfId, 3u, 0u, cb);
            }

            cb.Items = s_cities;
            cb.ItemTextSelector = s_name;
            cb.ItemDescriptionSelector = s_desc;
            cb.Value = CbValue;
            cb.HasValue = CbHasValue;
            cb.ValueChanged = new RaviaCallback<ValueCity>(this, s_onCb);
            cb.Clearable = true;
            cb.OnClear = new RaviaCallback(this, s_onCbClear);
            cb.Searchable = true;
            cb.SheetTitle = "Choose City";
            cb.TestId = "sheet-cb";
            b.RenderChild(cb, cbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 0u, out Autocomplete<ValueCity>? acSync, out ComponentId acSyncId))
            {
                acSync = new Autocomplete<ValueCity>();
                acSyncId = b.MountChild(selfId, 4u, 0u, acSync);
            }

            acSync.Items = s_cities;
            acSync.ItemTextSelector = s_name;
            acSync.ItemDescriptionSelector = s_desc;
            acSync.TestId = "sheet-ac-sync";
            b.RenderChild(acSync, acSyncId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 0u, out Autocomplete<ValueCity>? acFault, out ComponentId acFaultId))
            {
                acFault = new Autocomplete<ValueCity>();
                acFaultId = b.MountChild(selfId, 5u, 0u, acFault);
            }

            acFault.ItemsProvider = static (_, _) => ValueTask.FromException<IReadOnlyList<ValueCity>>(new InvalidOperationException("sheet fault"));
            acFault.DebounceMs = 5;
            acFault.ItemTextSelector = s_name;
            acFault.TestId = "sheet-ac-fault";
            b.RenderChild(acFault, acFaultId, paramsChanged: true);

            b.CloseBox();
        }
    }

    private sealed class ChipAndTagVariantsScene : RaviaComponent
    {
        private static readonly RaviaCallbackDelegate s_noop = static _ => { };
        private static readonly RaviaCallbackDelegate<IReadOnlyList<string>> s_onTags = static (o, v) =>
        {
            var s = (ChipAndTagVariantsScene)o;
            s.Tags = v;
            s.StateHasChanged();
        };

        public IReadOnlyList<string> Tags { get; set; } = Array.Empty<string>();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 8f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            RenderChip(ref b, selfId, 1u, "Filled", ChipVariant.Filled, RaviaIcon.Check, true, false, true);
            RenderChip(ref b, selfId, 2u, "Outlined", ChipVariant.Outlined, RaviaIcon.Star, false, true, false);
            RenderChip(ref b, selfId, 3u, "Tonal", ChipVariant.Tonal, RaviaIcon.Search, true, true, true);

            RenderFilter(ref b, selfId, 4u, "F1", RaviaIcon.Check, true, false);
            RenderFilter(ref b, selfId, 5u, "F2", RaviaIcon.Star, false, true);
            RenderFilter(ref b, selfId, 6u, "F3", null, true, true);

            if (!b.TryGetChild(selfId, 7u, 0u, out TagInput? ti, out ComponentId tiId))
            {
                ti = new TagInput();
                tiId = b.MountChild(selfId, 7u, 0u, ti);
            }

            ti.Tags = Tags;
            ti.TagsChanged = new RaviaCallback<IReadOnlyList<string>>(this, s_onTags);
            ti.MaxTags = 4;
            ti.Placeholder = "Add tags...";
            ti.TestId = "tag-paste";
            b.RenderChild(ti, tiId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 8u, 0u, out TagInput? tiDis, out ComponentId tiDisId))
            {
                tiDis = new TagInput();
                tiDisId = b.MountChild(selfId, 8u, 0u, tiDis);
            }

            tiDis.Tags = ["locked"];
            tiDis.Disabled = true;
            b.RenderChild(tiDis, tiDisId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 9u, 0u, out Autocomplete<ValueCity>? acFault, out ComponentId acFaultId))
            {
                acFault = new Autocomplete<ValueCity>();
                acFaultId = b.MountChild(selfId, 9u, 0u, acFault);
            }

            acFault.ItemsProvider = static (_, _) => ValueTask.FromException<IReadOnlyList<ValueCity>>(new InvalidOperationException("inline fault"));
            acFault.DebounceMs = 5;
            acFault.TestId = "ac-fault";
            b.RenderChild(acFault, acFaultId, paramsChanged: true);

            b.CloseBox();
        }

        private void RenderChip(scoped ref FrameBuilder b, ComponentId selfId, uint site, string label, ChipVariant v, RaviaIcon? icon, bool sel, bool dis, bool rem)
        {
            if (!b.TryGetChild(selfId, site, 0u, out Chip? c, out ComponentId cid))
            {
                c = new Chip();
                cid = b.MountChild(selfId, site, 0u, c);
            }

            c.Label = label;
            c.Variant = v;
            c.Icon = icon;
            c.Selected = sel;
            c.Disabled = dis;
            c.Removable = rem;
            c.OnClick = new RaviaCallback(this, s_noop);
            c.OnRemove = new RaviaCallback(this, s_noop);
            b.RenderChild(c, cid, paramsChanged: true);
        }

        private void RenderFilter(scoped ref FrameBuilder b, ComponentId selfId, uint site, string label, RaviaIcon? icon, bool sel, bool dis)
        {
            if (!b.TryGetChild(selfId, site, 0u, out FilterChip? c, out ComponentId cid))
            {
                c = new FilterChip();
                cid = b.MountChild(selfId, site, 0u, c);
            }

            c.Label = label;
            c.Icon = icon;
            c.Selected = sel;
            c.Disabled = dis;
            b.RenderChild(c, cid, paramsChanged: true);
        }
    }

    [Fact]
    public async Task LaneCW3a_Coverage_SheetSearch_SelectPopoverKeys_SearchBarAndDisabled()
    {
        // 1. SearchBar loading spinner, Escape/Clear/Submit, Disabled state, and Select searchable popover keyboard nav.
        using RaviaTestHost<SearchBarAndSelectCoverageScene> host = RaviaTestHost.Create(
            new SearchBarAndSelectCoverageScene(),
            new RaviaTestHostOptions { LogicalWidth = 900f, LogicalHeight = 640f });
        _ = host.PumpAndSettle();

        // Exercise SearchBar typing, Enter submit, clear button, Escape, loading spinner, and disabled state.
        await host.TapAsync(UiTarget.ByKey("cov-search"));
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleTextInput("hello"u8);
        await Task.Delay(25);
        _ = host.PumpAndSettle();
        Assert.Equal("hello", host.Root.LastSubmitted);
        _ = host.Controller.HandleKeyDown(KeyCode.Enter, KeyModifiers.None);
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByAriaLabel("Clear search"));
        _ = host.PumpAndSettle();
        Assert.True(host.Root.ClearCount >= 1);

        _ = host.Controller.HandleTextInput("esc"u8);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = host.PumpAndSettle();

        host.Root.SearchLoading = true;
        host.Root.MarkDirty();
        host.Pump();
        host.Pump();
        host.Root.SearchLoading = false;
        host.Root.SearchDisabled = true;
        host.Root.MarkDirty();
        _ = host.PumpAndSettle();

        // Exercise searchable Select popover: open, type filter, empty state, keyboard Down/Up/PageDown/PageUp/Home/End/Escape.
        await host.TapAsync(UiTarget.ByKey("cov-select"));
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleTextInput("zzzz"u8);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Down, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.Up, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.PageDown, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.PageUp, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.End, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.Home, KeyModifiers.None);
        _ = host.Pump();
        _ = host.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 0f, 0f, PointerButton.Primary));
        _ = host.PumpAndSettle();

        // Exercise non-searchable Select popover option-slot keyboard nav: PointerDown focuses option (without outside-click dismiss), then Down/Up/PageDown/PageUp/End/Home/Escape.
        await host.TapAsync(UiTarget.ByKey("cov-select-nosrch"));
        _ = host.PumpAndSettle();
        UiElementRef? alphaOpt = await host.FindByTextAsync("Alpha");
        if (alphaOpt is not null)
        {
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, alphaOpt.Bounds.CenterX, alphaOpt.Bounds.CenterY, PointerButton.Primary));
            _ = host.Pump();
        }

        _ = host.Controller.HandleKeyDown(KeyCode.Down, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.Up, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.PageDown, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.PageUp, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.End, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.Home, KeyModifiers.None);
        _ = host.Pump();
        _ = host.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 0f, 0f, PointerButton.Primary));
        _ = host.PumpAndSettle();

        // Exercise MultiSelect orphan SelectedValues preservation (Select.MultiSelect.cs) + toggle.
        await host.TapAsync(UiTarget.ByKey("cov-select-multi"));
        _ = host.PumpAndSettle();
        await host.TapAsync(UiTarget.ByText("Beta"));
        _ = host.PumpAndSettle();
        Assert.Contains("orphan-ext", host.Root.MultiValues);
        Assert.Contains("b", host.Root.MultiValues);
        _ = host.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = host.PumpAndSettle();

        // Exercise Desktop ComboBox searchable filter input ("zzz" empty state + "kr" filter).
        await host.TapAsync(UiTarget.ByKey("cov-cb"));
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleTextInput("zzzz"u8);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
        _ = host.Controller.HandleKeyDown(KeyCode.Backspace, KeyModifiers.None);
        _ = host.Controller.HandleTextInput("kr"u8);
        _ = host.PumpAndSettle();
        _ = host.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = host.PumpAndSettle();

        // 2. Compact sheet search input typing inside AutocompleteSheetModal and ComboBoxSheetModal.
        using RaviaTestHost<CompactPickerSheetsScene> sheetHost = RaviaTestHost.Create(
            new CompactPickerSheetsScene(),
            new RaviaTestHostOptions { LogicalWidth = 390f, LogicalHeight = 844f, InputModality = InputModality.Touch });
        _ = sheetHost.PumpAndSettle();

        await sheetHost.TapAsync(UiTarget.ByKey("sheet-ac"));
        sheetHost.Pump();
        sheetHost.Pump();
        await Task.Delay(50);
        _ = sheetHost.PumpAndSettle();
        // Focus sheet search box via Tab, type non-matching query for empty state, then Escape dismiss.
        _ = sheetHost.Controller.HandleKeyDown(KeyCode.Tab, KeyModifiers.None);
        _ = sheetHost.Controller.HandleTextInput("zzzz"u8);
        sheetHost.Pump();
        sheetHost.Pump();
        await Task.Delay(50);
        _ = sheetHost.PumpAndSettle();
        _ = sheetHost.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = sheetHost.PumpAndSettle();

        await sheetHost.TapAsync(UiTarget.ByKey("sheet-cb"));
        _ = sheetHost.PumpAndSettle();
        _ = sheetHost.Controller.HandleKeyDown(KeyCode.Tab, KeyModifiers.None);
        _ = sheetHost.Controller.HandleTextInput("zzzz"u8);
        _ = sheetHost.PumpAndSettle();
        _ = sheetHost.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = sheetHost.PumpAndSettle();

        // Sync Autocomplete in Compact Touch sheet mode -> exercises AutocompleteSheetModal.EnsureFiltered!
        await sheetHost.TapAsync(UiTarget.ByKey("sheet-ac-sync"));
        _ = sheetHost.PumpAndSettle();
        _ = sheetHost.Controller.HandleKeyDown(KeyCode.Tab, KeyModifiers.None);
        _ = sheetHost.Controller.HandleTextInput("kr"u8);
        _ = sheetHost.PumpAndSettle();
        await sheetHost.TapAsync(UiTarget.ByText("Krakow"));
        _ = sheetHost.PumpAndSettle();

        // Exercise Chip & FilterChip variants (Filled/Outlined/Tonal, Icon, Selected, Disabled, Clickable) + TagInput disabled/paste!
        using RaviaTestHost<ChipAndTagVariantsScene> variantHost = RaviaTestHost.Create(
            new ChipAndTagVariantsScene(),
            new RaviaTestHostOptions { LogicalWidth = 800f, LogicalHeight = 600f });
        _ = variantHost.PumpAndSettle();
        await variantHost.TapAsync(UiTarget.ByKey("tag-paste"));
        _ = variantHost.PumpAndSettle();
        _ = variantHost.Controller.HandleTextInput("one, two, three, "u8);
        _ = variantHost.PumpAndSettle();
        Assert.Contains("one", variantHost.Root.Tags);
        Assert.Contains("two", variantHost.Root.Tags);

        // Faulting async Autocomplete provider (inline + compact sheet) settles cleanly to 0% idle CPU.
        await variantHost.TapAsync(UiTarget.ByKey("ac-fault"));
        variantHost.Pump();
        await Task.Delay(35);
        _ = variantHost.PumpAndSettle();
        _ = variantHost.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = variantHost.PumpAndSettle();

        await sheetHost.TapAsync(UiTarget.ByKey("sheet-ac-fault"));
        sheetHost.Pump();
        sheetHost.Pump();
        await Task.Delay(35);
        _ = sheetHost.PumpAndSettle();
        _ = sheetHost.Controller.HandleKeyDown(KeyCode.Escape, KeyModifiers.None);
        _ = sheetHost.PumpAndSettle();
    }

    private sealed class SearchBarAndSelectCoverageScene : RaviaComponent
    {
        private static readonly SelectOption[] s_opts =
        [
            new("a", "Alpha"),
            new("b", "Beta"),
            new("c", "Gamma"),
            new("d", "Delta"),
            new("e", "Epsilon"),
            new("f", "Zeta"),
            new("g", "Eta"),
            new("h", "Theta"),
            new("i", "Iota"),
            new("j", "Kappa"),
        ];
        private static readonly ValueCity[] s_cities =
        [
            new(1, "Warsaw", "Poland"),
            new(2, "Krakow", "Poland"),
            new(3, "Gdansk", "Poland"),
        ];
        private static readonly Func<ValueCity, string> s_name = static c => c.Name;
        private static readonly RaviaCallbackDelegate<string> s_onSubmit = static (o, v) => ((SearchBarAndSelectCoverageScene)o).LastSubmitted = v;
        private static readonly RaviaCallbackDelegate s_onClear = static o => ((SearchBarAndSelectCoverageScene)o).ClearCount++;
        private static readonly RaviaCallbackDelegate<IReadOnlyList<string>> s_onMulti = static (o, v) =>
        {
            var s = (SearchBarAndSelectCoverageScene)o;
            s.MultiValues = v;
            s.StateHasChanged();
        };

        public bool SearchLoading { get; set; }
        public bool SearchDisabled { get; set; }
        public string? LastSubmitted { get; set; }
        public int ClearCount { get; set; }
        public IReadOnlyList<string> MultiValues { get; set; } = ["orphan-ext", "a"];

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(16f),
                GapRow = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root);

            if (!b.TryGetChild(selfId, 1u, 0u, out SearchBar? sb, out ComponentId sbId))
            {
                sb = new SearchBar();
                sbId = b.MountChild(selfId, 1u, 0u, sb);
            }

            sb.IsLoading = SearchLoading;
            sb.Disabled = SearchDisabled;
            sb.ShowClearButton = true;
            sb.DebounceMs = 10;
            sb.AriaLabel = "Find items";
            sb.OnSearch = new RaviaCallback<string>(this, s_onSubmit);
            sb.OnClear = new RaviaCallback(this, s_onClear);
            sb.TestId = "cov-search";
            b.RenderChild(sb, sbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 0u, out Select? sel, out ComponentId selId))
            {
                sel = new Select();
                selId = b.MountChild(selfId, 2u, 0u, sel);
            }

            sel.Options = s_opts;
            sel.Searchable = true;
            sel.TestId = "cov-select";
            b.RenderChild(sel, selId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 0u, out ComboBox<ValueCity>? cb, out ComponentId cbId))
            {
                cb = new ComboBox<ValueCity>();
                cbId = b.MountChild(selfId, 3u, 0u, cb);
            }

            cb.Items = s_cities;
            cb.ItemTextSelector = s_name;
            cb.Searchable = true;
            cb.TestId = "cov-cb";
            b.RenderChild(cb, cbId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 0u, out Autocomplete<ValueCity>? acDis, out ComponentId acDisId))
            {
                acDis = new Autocomplete<ValueCity>();
                acDisId = b.MountChild(selfId, 4u, 0u, acDis);
            }

            acDis.Items = s_cities;
            acDis.ItemTextSelector = s_name;
            acDis.Disabled = true;
            b.RenderChild(acDis, acDisId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 5u, 0u, out Select? selNoSrch, out ComponentId selNoSrchId))
            {
                selNoSrch = new Select();
                selNoSrchId = b.MountChild(selfId, 5u, 0u, selNoSrch);
            }

            selNoSrch.Options = s_opts;
            selNoSrch.Searchable = false;
            selNoSrch.TestId = "cov-select-nosrch";
            b.RenderChild(selNoSrch, selNoSrchId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 6u, 0u, out ComboBox<ValueCity>? cbDis, out ComponentId cbDisId))
            {
                cbDis = new ComboBox<ValueCity>();
                cbDisId = b.MountChild(selfId, 6u, 0u, cbDis);
            }

            cbDis.Items = s_cities;
            cbDis.ItemTextSelector = s_name;
            cbDis.Disabled = true;
            b.RenderChild(cbDis, cbDisId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 7u, 0u, out Select? selMulti, out ComponentId selMultiId))
            {
                selMulti = new Select();
                selMultiId = b.MountChild(selfId, 7u, 0u, selMulti);
            }

            selMulti.Options = s_opts;
            selMulti.MultiSelect = true;
            selMulti.SelectedValues = MultiValues;
            selMulti.SelectedValuesChanged = new RaviaCallback<IReadOnlyList<string>>(this, s_onMulti);
            selMulti.TestId = "cov-select-multi";
            b.RenderChild(selMulti, selMultiId, paramsChanged: true);

            b.CloseBox();
        }
    }
}
