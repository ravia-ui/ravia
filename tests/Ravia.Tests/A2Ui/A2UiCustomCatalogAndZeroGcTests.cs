using System.Text;
using System.Text.Json;
using Ravia.A2Ui;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests.A2Ui;

[A2UiCatalog("urn:ravia:test", Title = "Test Custom Catalog", Description = "Test custom widgets.")]
public static partial class TestA2UiCatalog;

[A2UiCatalogComponent("urn:ravia:test", "CustomMeter", Description = "Test custom meter with 2-way value")]
public sealed class CustomMeterWidget : RaviaComponent
{
    [Parameter]
    [A2UiProp("title", Required = true)]
    public string Title { get; set; } = string.Empty;

    [Parameter]
    [A2UiProp("score", TwoWay = true)]
    public double Score { get; set; }

    [Parameter]
    public RaviaCallback<double> ScoreChanged { get; set; }

    private static readonly KeyedEventThunk<int> s_onBump = static (owner, _, in _) =>
        ((CustomMeterWidget)owner).BumpScore();

    private void BumpScore() => ScoreChanged.Invoke(Score + 10.0);

    public override void DispatchEvent(int slotId, in UiEvent e) => _ = InvokeKeyedEvent(slotId, in e);

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style btnStyle = FrameBuilder.ButtonDefaultStyle with { MinHeight = Dimension.Px(34f), Padding = new Edges(6f, 12f, 6f, 12f) };
        uint idx = b.OpenButton(in btnStyle, selfId.Value, 1u, InteractionFlags.Clickable | InteractionFlags.Hoverable, eventSlotId: 1);
        b.SetTestId(idx, selfId.Value, 1u, "custom-meter-btn");
        b.BindKeyedEvent(selfId, 1u, 1, UiEventKind.Click, 0, s_onBump);
        Style textStyle = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in textStyle, $"{Title}: {Score:0}");
        b.CloseButton();
    }
}

[A2UiCatalogComponent("urn:ravia:test", "ZeroGcBadge", Description = "Zero-GC custom widget with @call string and two string-list props")]
public sealed class ZeroGcBadgeWidget : RaviaComponent
{
    private string _cachedTitle = string.Empty;
    private byte[] _titleUtf8 = Array.Empty<byte>();

    [Parameter]
    [A2UiProp("title")]
    public string Title { get; set; } = string.Empty;

    [Parameter]
    [A2UiProp("tagsA")]
    public IReadOnlyList<string> TagsA { get; set; } = Array.Empty<string>();

    [Parameter]
    [A2UiProp("tagsB")]
    public IReadOnlyList<string> TagsB { get; set; } = Array.Empty<string>();

    public override void Render(scoped ref FrameBuilder b)
    {
        if (!string.Equals(_cachedTitle, Title, StringComparison.Ordinal))
        {
            _cachedTitle = Title;
            _titleUtf8 = Encoding.UTF8.GetBytes(Title);
        }

        Style s = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in s, _titleUtf8);
    }
}

[Collection("GlobalRegistryAndZeroGc")]
public sealed class A2UiCustomCatalogAndZeroGcTests
{
    private sealed class SurfaceHostRoot : RaviaComponent
    {
        public A2UiSession? Session { get; set; }
        public string SurfaceId { get; set; } = "s1";
        public bool ForceChildRender { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out A2UiSurface? surface, out ComponentId childId))
            {
                surface = new A2UiSurface();
                childId = b.MountChild(selfId, 1u, 1u, surface);
            }

            bool changed = ForceChildRender ||
                           !ReferenceEquals(surface.Session, Session) ||
                           !string.Equals(surface.SurfaceId, SurfaceId, StringComparison.Ordinal);
            if (!ReferenceEquals(surface.Session, Session) ||
                !string.Equals(surface.SurfaceId, SurfaceId, StringComparison.Ordinal))
            {
                surface.Session = Session;
                surface.SurfaceId = SurfaceId;
            }

            b.RenderChild(surface, childId, paramsChanged: changed);
        }
    }

    [Fact]
    public async Task MustFail6_PreMountWakeup_SourceGeneratedCustomWidget_TwoWayBinding_AndManifest()
    {
        A2UiCatalogRegistry catalog = new A2UiCatalogBuilder()
            .AddBasicCatalog()
            .AddCatalog(TestA2UiCatalog.Instance)
            .Build();

        // Verify generated static JSON Schema manifest
        string manifestJson = A2UiCatalogManifestWriter.WriteCatalogManifestJson(catalog, "urn:ravia:test");
        using (JsonDocument doc = JsonDocument.Parse(manifestJson))
        {
            Assert.Equal("urn:ravia:test", doc.RootElement.GetProperty("catalogId").GetString());
            Assert.True(doc.RootElement.GetProperty("components").TryGetProperty("CustomMeter", out JsonElement meterSchema));
            Assert.True(meterSchema.GetProperty("properties").TryGetProperty("title", out _));
            Assert.True(meterSchema.GetProperty("properties").TryGetProperty("score", out _));
        }

        var session = new A2UiSession(catalog: catalog);

        // Mount <A2UiSurface> BEFORE createSurface arrives!
        var root = new SurfaceHostRoot { Session = session, SurfaceId = "delayed_s" };
        using RaviaTestHost<SurfaceHostRoot> host = RaviaTestHost.Create(root);
        Assert.Null(await host.FindByKeyAsync("custom-meter-btn"));

        // Enqueue createSurface from a background thread (mixed Basic Catalog + custom @catalogId)
        byte[] payload = Encoding.UTF8.GetBytes("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "delayed_s",
            "dataModel": { "meter": { "title": "Battery", "score": 40 } },
            "components": [
              { "id": "root", "component": "Column", "children": ["hdr", "meter1"] },
              { "id": "hdr", "component": "Text", "text": "Mixed Catalog Ready" },
              {
                "id": "meter1",
                "@catalogId": "urn:ravia:test",
                "component": "CustomMeter",
                "title": { "@path": "/meter/title" },
                "score": { "@path": "/meter/score" }
              }
            ]
          }
        }
        """);

        bool enqueued = await Task.Run(() => session.EnqueueMessage(payload, out _));
        Assert.True(enqueued);
        host.Pump();

        Assert.NotNull(await host.FindByTextAsync("Mixed Catalog Ready"));
        Assert.NotNull(await host.FindByTextAsync("Battery: 40"));

        // Clicking source-generated custom widget fires 2-way ScoreChanged -> /meter/score = 50
        await host.TapAsync(UiTarget.ByKey("custom-meter-btn"));
        Assert.True(session.TryGetSurface("delayed_s", out A2UiSurfaceState? state));
        Assert.True(state!.DataModel.TryGetValue("/meter/score", out A2UiValue scoreVal, out _));
        Assert.Equal(50.0, scoreVal.NumberValue);
        Assert.NotNull(await host.FindByTextAsync("Battery: 50"));
    }

    [Fact]
    public async Task MustFail7_SteadyStateZeroGc_Across60Frames_Hover_AndIdleZeroDemand()
    {
        A2UiCatalogRegistry catalog = new A2UiCatalogBuilder()
            .AddBasicCatalog()
            .AddCatalog(TestA2UiCatalog.Instance)
            .Build();
        var session = new A2UiSession(catalog: catalog);

        // Full Must-Fail #7 surface: Markdown Text, templated List, Tabs, TextField short+long,
        // CheckBox, ChoicePicker, Slider, DateTimeInput, and custom @catalogId widget with @call + 2 string lists.
        var sb = new StringBuilder();
        sb.Append("""{"version":"1.0","createSurface":{"surfaceId":"zgc","dataModel":{"user":{"name":"Ada","bio":"Multi-line bio","active":true,"seat":"window","score":75,"when":"2026-12-07T09:30:00"},"tagsA":["fast","gpu"],"tagsB":["aot","zero-gc"],"items":[""");
        for (int i = 0; i < 40; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append("{\"label\":\"Item ").Append(i).Append("\"}");
        }

        sb.Append("""]},"components":[{"id":"root","component":"Column","children":["title","md","badge","tabs","row","tf","ta","cb","cp","sl","dt","list"]},{"id":"title","component":"Text","variant":"h2","text":{"@path":"/user/name"}},{"id":"md","component":"Text","text":"Status: **Online** with `0 B` GC"},{"id":"badge","@catalogId":"urn:ravia:test","component":"ZeroGcBadge","title":{"@call":"formatString","args":{"value":"User ${/user/name}"}},"tagsA":{"@path":"/tagsA"},"tagsB":{"@path":"/tagsB"}},{"id":"tabs","component":"Tabs","tabs":[{"title":"Overview","child":"tab_body"},{"title":"Details","child":"tab_body"}]},{"id":"tab_body","component":"Text","text":"Tab Content"},{"id":"row","component":"Row","children":["btn"]},{"id":"btn","component":"Button","child":"btn_lbl","action":{"event":{"name":"ping"}}},{"id":"btn_lbl","component":"Text","text":"Ping"},{"id":"tf","component":"TextField","label":"User","variant":"shortText","value":{"@path":"/user/name"}},{"id":"ta","component":"TextField","label":"Bio","variant":"longText","value":{"@path":"/user/bio"}},{"id":"cb","component":"CheckBox","label":"Active","value":{"@path":"/user/active"}},{"id":"cp","component":"ChoicePicker","label":"Seat","displayStyle":"chips","value":{"@path":"/user/seat"},"options":[{"label":"Window","value":"window"},{"label":"Aisle","value":"aisle"}]},{"id":"sl","component":"Slider","label":"Score","min":0,"max":100,"value":{"@path":"/user/score"}},{"id":"dt","component":"DateTimeInput","label":"When","enableDate":true,"enableTime":true,"min":"2020-01-01","max":"2030-12-31","value":{"@path":"/user/when"}},{"id":"list","component":"List","direction":"vertical","maxHeight":220,"children":{"componentId":"row_tpl","path":"/items"}},{"id":"row_tpl","component":"Text","text":{"@path":"label"}}]}}""");

        Assert.True(session.IngestMessage(Encoding.UTF8.GetBytes(sb.ToString())));

        var root = new SurfaceHostRoot { Session = session, SurfaceId = "zgc", ForceChildRender = true };
        using RaviaTestHost<SurfaceHostRoot> host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 800f, LogicalHeight = 1400f });

        // Warm up caches, JIT, layout, pointer hover, and wheel scroll
        for (int i = 0; i < 6; i++)
        {
            _ = host.StepFrame();
        }

        await host.MovePointerAsync(120f, 120f);
        await host.MovePointerAsync(160f, 180f);
        UiElementRef? listItem = await host.FindByTextAsync("Item 0");
        Assert.NotNull(listItem);
        float scrollX = listItem!.ClippedBounds.CenterX;
        float scrollY = listItem.ClippedBounds.CenterY;
        var warmWheel = new PointerInputEvent(PointerEventKind.Scroll, scrollX, scrollY, scrollDeltaY: -24f, modality: InputModality.Pointer);
        _ = host.Controller.HandlePointerEvent(in warmWheel);
        _ = host.StepFrame();
        _ = host.Pump();

        // 1. Verify 0 idle demands when nothing is dirty
        FrameStepResult idle1 = host.Pump();
        FrameStepResult idle2 = host.Pump();
        Assert.Equal(FrameStepKind.Idle, idle1.Kind);
        Assert.Equal(FrameStepKind.Idle, idle2.Kind);

        // 2. Measure 30 forced A2UiSurface.Render frames (hover + wheel scroll) strictly at 0 B managed GC
        long beforeForced = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 30; frame++)
        {
            float x = 100f + ((frame % 5) * 20f);
            float y = 100f + ((frame % 3) * 15f);
            var move = new PointerInputEvent(PointerEventKind.Move, x, y, modality: InputModality.Pointer);
            _ = host.Controller.HandlePointerEvent(in move);
            if ((frame & 3) == 0)
            {
                float dy = (frame & 4) == 0 ? -16f : 16f;
                var wheel = new PointerInputEvent(PointerEventKind.Scroll, scrollX, scrollY, scrollDeltaY: dy, modality: InputModality.Pointer);
                _ = host.Controller.HandlePointerEvent(in wheel);
            }

            _ = host.StepFrame();
        }

        long forcedDelta = GC.GetAllocatedBytesForCurrentThread() - beforeForced;
        Assert.Equal(0L, forcedDelta);

        // 3. Measure 30 memoized unchanged frames strictly at 0 B managed GC
        root.ForceChildRender = false;
        _ = host.StepFrame();
        long beforeMemo = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 30; frame++)
        {
            _ = host.StepFrame();
        }

        long memoDelta = GC.GetAllocatedBytesForCurrentThread() - beforeMemo;
        Assert.Equal(0L, memoDelta);
    }
}
