using System.Buffers;
using System.Text;
using System.Text.Json;
using Ravia.A2Ui;
using Ravia.A2Ui.Video;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests.A2Ui;

[A2UiCatalog("urn:ravia:alltypes", Title = "All Types Catalog", Description = "Exercises all generated prop & two-way binder paths.")]
public static partial class AllTypesA2UiCatalog;

[A2UiCatalogComponent("urn:ravia:alltypes", "AllTypesWidget", Description = "Widget exercising every supported prop type.")]
public sealed class AllTypesWidget : RaviaComponent
{
    [Parameter]
    [A2UiProp("text", Required = true)]
    public string Text { get; set; } = string.Empty;

    [Parameter]
    [A2UiProp("optText", TwoWay = true)]
    public string? OptText { get; set; }

    [Parameter]
    public RaviaCallback<string?> OptTextChanged { get; set; }

    [Parameter]
    [A2UiProp("flag", TwoWay = true)]
    public bool Flag { get; set; }

    [Parameter]
    public RaviaCallback<bool> FlagChanged { get; set; }

    [Parameter]
    [A2UiProp("optFlag")]
    public bool? OptFlag { get; set; }

    [Parameter]
    [A2UiProp("count", TwoWay = true)]
    public int Count { get; set; }

    [Parameter]
    public RaviaCallback<int> CountChanged { get; set; }

    [Parameter]
    [A2UiProp("optCount")]
    public int? OptCount { get; set; }

    [Parameter]
    [A2UiProp("big", TwoWay = true)]
    public long Big { get; set; }

    [Parameter]
    public RaviaCallback<long> BigChanged { get; set; }

    [Parameter]
    [A2UiProp("optBig")]
    public long? OptBig { get; set; }

    [Parameter]
    [A2UiProp("ratio", TwoWay = true)]
    public float Ratio { get; set; }

    [Parameter]
    public RaviaCallback<float> RatioChanged { get; set; }

    [Parameter]
    [A2UiProp("optRatio")]
    public float? OptRatio { get; set; }

    [Parameter]
    [A2UiProp("precise")]
    public double Precise { get; set; }

    [Parameter]
    [A2UiProp("optPrecise")]
    public double? OptPrecise { get; set; }

    [Parameter]
    [A2UiProp("tags")]
    public IReadOnlyList<string> Tags { get; set; } = Array.Empty<string>();

    private static readonly KeyedEventThunk<int> s_onMutateAll = static (owner, _, in _) =>
        ((AllTypesWidget)owner).MutateAll();

    private void MutateAll()
    {
        OptTextChanged.Invoke("mutated");
        FlagChanged.Invoke(!Flag);
        CountChanged.Invoke(Count + 1);
        BigChanged.Invoke(Big + 10L);
        RatioChanged.Invoke(Ratio + 0.5f);
    }

    public override void DispatchEvent(int slotId, in UiEvent e) => _ = InvokeKeyedEvent(slotId, in e);

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style btnStyle = FrameBuilder.ButtonDefaultStyle with { MinHeight = Dimension.Px(34f), Padding = new Edges(6f, 10f, 6f, 10f) };
        uint idx = b.OpenButton(in btnStyle, selfId.Value, 1u, InteractionFlags.Clickable | InteractionFlags.Hoverable, eventSlotId: 1);
        b.SetTestId(idx, selfId.Value, 1u, "alltypes-btn");
        b.BindKeyedEvent(selfId, 1u, 1, UiEventKind.Click, 0, s_onMutateAll);
        Style txtStyle = Style.Default with { FontSize = 13f, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in txtStyle, $"{Text}|{OptText}|{Flag}|{Count}|{Big}|{Ratio:0.0}|{Precise:0.0}|{Tags.Count}");
        b.CloseButton();
    }
}

public sealed class A2UiEdgeCasesAndCoverageTests
{
    private sealed class HostWrapper : RaviaComponent
    {
        public A2UiSession? Session { get; set; }
        public string SurfaceId { get; set; } = "s1";
        public A2UiSurfaceOptions? Options { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out A2UiSurface? surface, out ComponentId childId))
            {
                surface = new A2UiSurface();
                childId = b.MountChild(selfId, 1u, 1u, surface);
            }

            surface.Session = Session;
            surface.SurfaceId = SurfaceId;
            surface.Options = Options;
            b.RenderChild(surface, childId, paramsChanged: true);
        }
    }

    [Fact]
    public void BasicCatalogManifest_AndAllTypesGeneratedCatalog_RoundTrip()
    {
        A2UiCatalogRegistry catalog = new A2UiCatalogBuilder()
            .AddBasicCatalog()
            .AddCatalog(AllTypesA2UiCatalog.Instance)
            .Build();

        // Full Basic Catalog schema (18 components + 14 functions)
        string basicSchema = A2UiCatalogManifestWriter.WriteCatalogManifestJson(catalog, A2UiConstants.BasicCatalogId);
        using (JsonDocument doc = JsonDocument.Parse(basicSchema))
        {
            JsonElement comps = doc.RootElement.GetProperty("components");
            string[] expected =
            [
                "Row", "Column", "List", "Card", "Tabs", "Modal", "Divider", "Text", "Image",
                "Icon", "Video", "AudioPlayer", "Button", "TextField", "CheckBox", "ChoicePicker",
                "Slider", "DateTimeInput",
            ];
            foreach (string name in expected)
            {
                Assert.True(comps.TryGetProperty(name, out _), $"Missing Basic Catalog schema for {name}");
            }

            Assert.True(doc.RootElement.TryGetProperty("functions", out JsonElement funcs));
            Assert.True(funcs.EnumerateObject().Count() >= 14);
        }

        // Custom AllTypes catalog schema
        string allTypesSchema = A2UiCatalogManifestWriter.WriteCatalogManifestJson(catalog, "urn:ravia:alltypes");
        Assert.Contains("AllTypesWidget", allTypesSchema, StringComparison.Ordinal);
        Assert.Contains("optPrecise", allTypesSchema, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AllTypesGeneratedComponent_ResolvesAndMutatesEveryType()
    {
        A2UiCatalogRegistry catalog = new A2UiCatalogBuilder()
            .AddBasicCatalog()
            .AddCatalog(AllTypesA2UiCatalog.Instance)
            .Build();
        var session = new A2UiSession(catalog: catalog);

        Assert.True(session.IngestMessage("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "s1",
            "dataModel": {
              "t": "hello",
              "ot": "init",
              "f": false,
              "of": true,
              "c": 7,
              "oc": 8,
              "b": 100,
              "ob": 200,
              "r": 1.5,
              "or": 2.5,
              "p": 3.25,
              "op": 4.5,
              "tags": ["a", "b"]
            },
            "components": [
              {
                "id": "root",
                "@catalogId": "urn:ravia:alltypes",
                "component": "AllTypesWidget",
                "text": { "@path": "/t" },
                "optText": { "@path": "/ot" },
                "flag": { "@path": "/f" },
                "optFlag": { "@path": "/of" },
                "count": { "@path": "/c" },
                "optCount": { "@path": "/oc" },
                "big": { "@path": "/b" },
                "optBig": { "@path": "/ob" },
                "ratio": { "@path": "/r" },
                "optRatio": { "@path": "/or" },
                "precise": { "@path": "/p" },
                "optPrecise": { "@path": "/op" },
                "tags": { "@path": "/tags" }
              }
            ]
          }
        }
        """u8));

        var wrapper = new HostWrapper { Session = session, SurfaceId = "s1" };
        using RaviaTestHost<HostWrapper> host = RaviaTestHost.Create(wrapper);

        Assert.NotNull(await host.FindByTextAsync("hello|init|False|7|100|1.5|3.3|2", TextMatchMode.Contains));
        await host.TapAsync(UiTarget.ByKey("alltypes-btn"));

        Assert.True(session.TryGetSurface("s1", out A2UiSurfaceState? state));
        Assert.True(state!.DataModel.TryGetValue("/ot", out A2UiValue ot, out _));
        Assert.Equal("mutated", ot.StringValue);
        Assert.True(state.DataModel.TryGetValue("/f", out A2UiValue f, out _));
        Assert.True(f.BoolValue);
        Assert.True(state.DataModel.TryGetValue("/c", out A2UiValue c, out _));
        Assert.Equal(8.0, c.NumberValue);
        Assert.True(state.DataModel.TryGetValue("/b", out A2UiValue bVal, out _));
        Assert.Equal(110.0, bVal.NumberValue);
        Assert.True(state.DataModel.TryGetValue("/r", out A2UiValue rVal, out _));
        Assert.Equal(2.0, rVal.NumberValue);
    }

    [Fact]
    public void DataModel_AndValue_EdgeCases_Limits_Serialization()
    {
        var dm = new A2UiDataModel(maxNodes: 24);
        Assert.True(dm.TryGetValue("/", out A2UiValue rootVal, out _));
        Assert.Equal(A2UiValueKind.Object, rootVal.Kind);
        Assert.True(dm.TryGetValueAbsolute("/".AsSpan(), out _, out _));

        // Populate object + array via TryApplyJson
        var r1 = new Utf8JsonReader("""{"arr":[1,"two",true,false,null,{"k":"v"}],"num":42.5}"""u8);
        r1.Read();
        Assert.True(dm.TryApplyJson("/", ref r1, maxDepth: 16, out _));

        // Array append via '/-' and element replace + relative scope walk
        Assert.True(dm.TrySetScalar("/arr/-", A2UiValue.FromString("appended"), out _));
        Assert.True(dm.TryGetValueAbsolute("/arr/6".AsSpan(), out A2UiValue app, out _));
        Assert.Equal("appended", app.StringValue);
        Assert.True(dm.TryGetValue("k", out A2UiValue relK, out _, scopePrefix: "/arr/5"));
        Assert.Equal("v", relK.StringValue);
        Assert.True(dm.TrySetScalar("/arr/0", A2UiValue.FromNumber(99), out _));

        // Out-of-bounds array delete & invalid index
        var rNull = new Utf8JsonReader("null"u8);
        rNull.Read();
        Assert.False(dm.TryApplyJson("/arr/99", ref rNull, maxDepth: 16, out A2UiProtocolError oobErr));
        Assert.Equal(A2UiErrorCode.SchemaViolation, oobErr.Code);

        // TrySetStringArray + serialization roundtrip including NaN -> null
        Assert.True(dm.TrySetStringArray("/strList", ["x", "y"], out _));
        byte[] jsonBytes = A2UiProtocolSerializer.SerializeDataModelUtf8(dm);
        string json = Encoding.UTF8.GetString(jsonBytes);
        Assert.Contains("\"appended\"", json, StringComparison.Ordinal);
        Assert.Contains("\"strList\":[\"x\",\"y\"]", json, StringComparison.Ordinal);

        var buf = new ArrayBufferWriter<byte>(64);
        using (var writer = new Utf8JsonWriter(buf))
        {
            writer.WriteStartArray();
            dm.WriteValue(writer, A2UiValue.FromNumber(double.NaN));
            dm.WriteValue(writer, A2UiValue.Undefined);
            dm.WriteValue(writer, A2UiValue.True);
            dm.WriteValue(writer, A2UiValue.FromString("hi"));
            writer.WriteEndArray();
        }

        Assert.Equal("[null,null,true,\"hi\"]", Encoding.UTF8.GetString(buf.WrittenSpan));

        // MaxJsonDepth rejection
        var deepReader = new Utf8JsonReader("{\"a\":{\"b\":{\"c\":1}}}"u8);
        deepReader.Read();
        Assert.False(dm.TryApplyJson("/deep", ref deepReader, maxDepth: 1, out A2UiProtocolError depthErr));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, depthErr.Code);

        // A2UiValue equality, hashing, coercion, UTF-8
        A2UiValue vNum = A2UiValue.FromNumber(12.5);
        A2UiValue vStr = A2UiValue.FromString("12.5");
        A2UiValue vBool = A2UiValue.True;
        A2UiValue vNull = A2UiValue.Null;
        Assert.True(vNum.TryGetNumber(out double n1) && n1 == 12.5);
        Assert.True(vStr.TryGetNumber(out double n2) && n2 == 12.5);
        Assert.False(vBool.TryGetNumber(out _));
        Assert.True(vBool.ToBoolean(dm));
        Assert.True(vNum.ToBoolean(dm));
        Assert.False(vNull.ToBoolean(dm));
        Assert.Equal("true", vBool.ToDisplayString());
        Assert.Equal("12.5", vNum.ToDisplayString());
        Assert.Equal("12.5", Encoding.UTF8.GetString(vStr.AsUtf8Span()));
        Assert.True(vNum.Equals(A2UiValue.FromNumber(12.5)));
        Assert.Equal(vNum.GetHashCode(), A2UiValue.FromNumber(12.5).GetHashCode());
        Assert.NotEqual(vNum.ToDisplayString(), vNull.ToDisplayString());

        dm.Clear();
        Assert.Equal(1, dm.LiveNodeCount);
    }

    [Fact]
    public async Task ProtocolParser_Session_StreamReader_Serializer_AndJsonContext_EdgeCases()
    {
        var limits = new A2UiLimits
        {
            MaxMessageBytes = 512,
            MaxPendingMessages = 2,
            MaxComponentsPerSurface = 2,
        };
        var outMsgs = new List<A2UiClientMessage>();
        var errors = new List<A2UiProtocolError>();
        var session = new A2UiSession(limits: limits);
        session.ClientMessageProduced += m => outMsgs.Add(m);
        session.ProtocolErrorOccurred += e => errors.Add(e);

        // Empty / invalid JSON / oversized message / missing envelope key
        Assert.False(session.IngestMessage(ReadOnlySpan<byte>.Empty, out A2UiProtocolError eEmpty));
        Assert.Equal(A2UiErrorCode.InvalidMessage, eEmpty.Code);
        Assert.False(session.IngestMessage("{not-json"u8, out A2UiProtocolError eBad));
        Assert.Equal(A2UiErrorCode.InvalidMessage, eBad.Code);
        Assert.False(session.IngestMessage(new byte[600], out A2UiProtocolError eBig));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, eBig.Code);
        Assert.False(session.IngestMessage("""{"version":"1.0"}"""u8, out A2UiProtocolError eNoKey));
        Assert.Equal(A2UiErrorCode.InvalidMessage, eNoKey.Code);

        // Unknown surface for updateComponents & updateDataModel
        Assert.False(session.IngestMessage("""{"version":"1.0","updateComponents":{"surfaceId":"nope","components":[]}}"""u8, out A2UiProtocolError eUnk1));
        Assert.Equal(A2UiErrorCode.UnknownSurface, eUnk1.Code);
        Assert.False(session.IngestMessage("""{"version":"1.0","updateDataModel":{"surfaceId":"nope","path":"/a","value":1}}"""u8, out A2UiProtocolError eUnk2));
        Assert.Equal(A2UiErrorCode.UnknownSurface, eUnk2.Code);

        // MaxComponentsPerSurface overflow
        Assert.False(session.IngestMessage("""
        {"version":"1.0","createSurface":{"surfaceId":"s1","components":[{"id":"a","component":"Text","text":"1"},{"id":"b","component":"Text","text":"2"},{"id":"c","component":"Text","text":"3"}]}}
        """u8, out A2UiProtocolError eMaxComp));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, eMaxComp.Code);

        // Valid surface + CallAgentFunction cancelled on deleteSurface
        Assert.True(session.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"s1","components":[{"id":"root","component":"Text","text":"ok"}]}}"""u8));
        Task<A2UiAgentFunctionResult> pendingRpc = session.CallAgentFunctionAsync(
            "s1",
            new A2UiFunctionCall("remoteOp", null, Array.Empty<A2UiNamedArg>()),
            Array.Empty<A2UiResolvedProperty>());
        Assert.True(session.IngestMessage("""{"version":"1.0","deleteSurface":{"surfaceId":"s1"}}"""u8));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pendingRpc);

        // Remote error agentFunctionResponse
        Assert.True(session.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"s2","components":[{"id":"root","component":"Text","text":"ok"}]}}"""u8));
        outMsgs.Clear();
        Task<A2UiAgentFunctionResult> errRpc = session.CallAgentFunctionAsync(
            "s2",
            new A2UiFunctionCall("failOp", null, Array.Empty<A2UiNamedArg>()),
            Array.Empty<A2UiResolvedProperty>());
        string callId = Assert.Single(outMsgs).FunctionCallId!;
        Assert.True(session.IngestMessage(
            "{\"version\":\"1.0\",\"agentFunctionResponse\":{\"functionCallId\":\"" + callId + "\",\"error\":{\"code\":\"ERR\",\"message\":\"boom\"}}}"));
        A2UiAgentFunctionResult errRes = await errRpc;
        Assert.False(errRes.Succeeded);
        Assert.Contains("boom", errRes.Error.Message, StringComparison.Ordinal);

        // Unknown renderer function produces RendererFunctionResponse with error
        outMsgs.Clear();
        Assert.True(session.IngestMessage("""{"version":"1.0","callRendererFunction":{"surfaceId":"s2","functionCallId":"rf1","call":{"@call":"missingFn"}}}"""u8));
        A2UiClientMessage rfErr = Assert.Single(outMsgs);
        Assert.Equal(A2UiClientMessageKind.RendererFunctionResponse, rfErr.Kind);
        Assert.True(rfErr.HasError);
        string rfJson = A2UiProtocolSerializer.SerializeToString(in rfErr);
        Assert.Contains("\"error\"", rfJson, StringComparison.Ordinal);

        // Error message serialization & NativeAOT A2UiJsonContext round-trip
        var errMsg = A2UiClientMessage.CreateError(new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "bad field", "s2", "/x"));
        string errMsgJson = A2UiProtocolSerializer.SerializeToString(in errMsg);
        Assert.Contains("\"bad field\"", errMsgJson, StringComparison.Ordinal);

        var dto = new A2UiErrorEnvelopeDto
        {
            Error = new A2UiErrorWireDto { Code = "SCHEMA_VIOLATION", Message = "bad", SurfaceId = "s2", Path = "/x" },
        };
        string dtoJson = JsonSerializer.Serialize(dto, A2UiJsonContext.Default.A2UiErrorEnvelopeDto);
        A2UiErrorEnvelopeDto? back = JsonSerializer.Deserialize(dtoJson, A2UiJsonContext.Default.A2UiErrorEnvelopeDto);
        Assert.NotNull(back);
        Assert.Equal("SCHEMA_VIOLATION", back!.Error.Code);

        // MaxPendingMessages overflow + IngestJsonLinesAsync(Stream) with SSE "data:" framing
        Assert.True(session.EnqueueMessage("""{"version":"1.0","deleteSurface":{"surfaceId":"x1"}}"""u8, out _));
        Assert.True(session.EnqueueMessage("""{"version":"1.0","deleteSurface":{"surfaceId":"x2"}}"""u8, out _));
        Assert.False(session.EnqueueMessage("""{"version":"1.0","deleteSurface":{"surfaceId":"x3"}}"""u8, out A2UiProtocolError qErr));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, qErr.Code);
        session.FlushPending();

        string ssePayload = "data: {\"version\":\"1.0\",\"updateDataModel\":{\"surfaceId\":\"s2\",\"path\":\"/k\",\"value\":\"fromSse\"}}\n\n";
        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(ssePayload));
        int streamed = await session.IngestJsonLinesAsync(ms);
        Assert.Equal(1, streamed);
        session.FlushPending();
        Assert.True(session.TryGetSurface("s2", out A2UiSurfaceState? s2));
        Assert.True(s2!.DataModel.TryGetValue("/k", out A2UiValue kv, out _));
        Assert.Equal("fromSse", kv.StringValue);
    }

    [Fact]
    public void Formatting_Validation_Markdown_Icons_AndMediaAdapter_EdgeCases()
    {
        var catalog = A2UiCatalogRegistry.BasicDefault;
        var dm = new A2UiDataModel();
        var ctx = new A2UiEvalContext(dm, catalog.Functions, A2UiLimits.Default, A2UiSurfaceOptions.Default, null, A2UiInvocationOrigin.PassiveExpression, 0);

        // formatDate variants: long, full, time, datetime, custom, invalid
        foreach (string fmt in new[] { "short", "medium", "long", "full", "time", "datetime", "yyyy/MM/dd" })
        {
            var call = new A2UiFunctionCall("formatDate", null, [
                new A2UiNamedArg("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("2026-12-07T14:30:00Z"))),
                new A2UiNamedArg("format", A2UiDynamicValue.FromLiteral(A2UiValue.FromString(fmt))),
            ]);
            A2UiFunctionResult res = A2UiExpressionEvaluator.Evaluate(A2UiDynamicValue.FromCall(call), in ctx);
            Assert.False(res.HasError);
            Assert.False(string.IsNullOrEmpty(res.Value.StringValue));
        }

        // formatNumber without decimals & grouping:false; formatCurrency multiple ISO codes
        var fnNoGrp = new A2UiFunctionCall("formatNumber", null, [
            new A2UiNamedArg("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(1234.5))),
            new A2UiNamedArg("grouping", A2UiDynamicValue.FromLiteral(A2UiValue.False)),
        ]);
        Assert.Equal("1234.5", A2UiExpressionEvaluator.Evaluate(A2UiDynamicValue.FromCall(fnNoGrp), in ctx).Value.StringValue);

        foreach (string cur in new[] { "GBP", "PLN", "CHF", "KRW", "XYZ" })
        {
            var fc = new A2UiFunctionCall("formatCurrency", null, [
                new A2UiNamedArg("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(12))),
                new A2UiNamedArg("currency", A2UiDynamicValue.FromLiteral(A2UiValue.FromString(cur))),
            ]);
            Assert.False(A2UiExpressionEvaluator.Evaluate(A2UiDynamicValue.FromCall(fc), in ctx).HasError);
        }

        // pluralize zero/one/two/other
        foreach (double count in new[] { 0d, 1d, 2d, 5d })
        {
            var pl = new A2UiFunctionCall("pluralize", null, [
                new A2UiNamedArg("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(count))),
                new A2UiNamedArg("zero", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("none"))),
                new A2UiNamedArg("one", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("one"))),
                new A2UiNamedArg("two", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("two"))),
                new A2UiNamedArg("other", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("many"))),
            ]);
            Assert.False(string.IsNullOrEmpty(A2UiExpressionEvaluator.Evaluate(A2UiDynamicValue.FromCall(pl), in ctx).Value.StringValue));
        }

        // Invalid regex returns false without throwing; logic and/or/not edge cases
        var badRe = new A2UiFunctionCall("regex", null, [
            new A2UiNamedArg("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("abc"))),
            new A2UiNamedArg("pattern", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("[unclosed"))),
        ]);
        Assert.False(A2UiExpressionEvaluator.Evaluate(A2UiDynamicValue.FromCall(badRe), in ctx).Value.BoolValue);

        // Markdown edge cases & Icon map coverage
        Assert.Null(A2UiMarkdownParser.TryParse("plain text without markdown"));
        A2UiMarkdownSpan[]? spans = A2UiMarkdownParser.TryParse("**bold** *em* `code` [link](https://ravia.dev) [bad](javascript:alert(1)) *unclosed");
        Assert.NotNull(spans);
        Assert.Contains(spans!, s => s.LinkUrl == "https://ravia.dev");
        Assert.DoesNotContain(spans!, s => s.LinkUrl is not null && s.LinkUrl.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(RaviaIcon.Check, A2UiIconMap.Resolve("check"));
        Assert.Equal(RaviaIcon.Close, A2UiIconMap.Resolve("close"));
        Assert.Equal(RaviaIcon.Search, A2UiIconMap.Resolve("search"));
        Assert.Equal(RaviaIcon.Settings, A2UiIconMap.Resolve("settings"));
        Assert.Equal(RaviaIcon.Home, A2UiIconMap.Resolve("home"));
        Assert.Equal(RaviaIcon.ArrowLeft, A2UiIconMap.Resolve("arrowBack"));
        Assert.Equal(RaviaIcon.Warning, A2UiIconMap.Resolve("warning"));
        Assert.Equal(RaviaIcon.Error, A2UiIconMap.Resolve("error"));
        Assert.Equal(RaviaIcon.Info, A2UiIconMap.Resolve("info"));
        Assert.Equal(RaviaIcon.Calendar, A2UiIconMap.Resolve("calendar"));
        Assert.Equal(RaviaIcon.Play, A2UiIconMap.Resolve("play"));
        Assert.Equal(RaviaIcon.Pause, A2UiIconMap.Resolve("pause"));
        Assert.Equal(RaviaIcon.Info, A2UiIconMap.Resolve("unknown_icon"));

        // RaviaVideoMediaAdapter edge cases
        Assert.NotNull(RaviaVideoMediaAdapter.Instance);
    }

    [Fact]
    public async Task Pickers_Checkboxes_Filter_DateOnly_TimeOnly_VerticalDivider_AndBlockedMedia()
    {
        var session = new A2UiSession(options: new A2UiSurfaceOptions { TestIdPrefix = "p-" });
        Assert.True(session.IngestMessage("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "s1",
            "dataModel": {
              "single": "opt1",
              "dateOnly": "2026-12-07",
              "timeOnly": "14:45",
              "val": 25
            },
            "components": [
              { "id": "root", "component": "Column", "children": ["h1", "h3", "h4", "h5", "cap", "div_v", "img_bad", "vid_bad", "cp_chk", "dt_d", "dt_t", "sl"] },
              { "id": "h1", "component": "Text", "variant": "h1", "text": "H1" },
              { "id": "h3", "component": "Text", "variant": "h3", "text": "H3" },
              { "id": "h4", "component": "Text", "variant": "h4", "text": "H4" },
              { "id": "h5", "component": "Text", "variant": "h5", "text": "H5" },
              { "id": "cap", "component": "Text", "variant": "caption", "text": "Cap" },
              { "id": "div_v", "component": "Divider", "axis": "vertical" },
              { "id": "img_bad", "component": "Image", "url": "file:///etc/passwd", "variant": "avatar", "fit": "contain" },
              { "id": "vid_bad", "component": "Video", "url": "javascript:alert(1)", "title": "Bad Vid" },
              {
                "id": "cp_chk",
                "component": "ChoicePicker",
                "label": "Mode",
                "displayStyle": "checkbox",
                "filterable": true,
                "value": { "@path": "/single" },
                "options": [
                  { "label": "Alpha", "value": "opt1" },
                  { "label": "Beta", "value": "opt2" }
                ]
              },
              { "id": "dt_d", "component": "DateTimeInput", "label": "Only Date", "enableDate": true, "enableTime": false, "value": { "@path": "/dateOnly" } },
              { "id": "dt_t", "component": "DateTimeInput", "label": "Only Time", "enableDate": false, "enableTime": true, "value": { "@path": "/timeOnly" } },
              { "id": "sl", "component": "Slider", "min": 0, "max": 100, "value": { "@path": "/val" } }
            ]
          }
        }
        """u8));

        var wrapper = new HostWrapper { Session = session, SurfaceId = "s1", Options = session.Options };
        using RaviaTestHost<HostWrapper> host = RaviaTestHost.Create(wrapper, new RaviaTestHostOptions { LogicalHeight = 1400f });

        Assert.NotNull(await host.FindByTextAsync("Blocked media URL"));
        await host.TapAsync(UiTarget.ByText("Beta"));
        Assert.True(session.TryGetSurface("s1", out A2UiSurfaceState? state));
        Assert.True(state!.DataModel.TryGetValue("/single", out A2UiValue sv, out _));
        Assert.Equal("opt2", sv.StringValue);
    }

    [Fact]
    public async Task Logic_Validation_Value_AndInteractiveDisplayBranches_Coverage()
    {
        var dm = new A2UiDataModel();
        var rInit = new Utf8JsonReader("""{"emptyStr":"","str":"hi","zero":0,"num":5,"arr":[],"arr2":[1,2],"obj":{},"obj2":{"a":1},"boolF":false,"boolT":true}"""u8);
        rInit.Read();
        Assert.True(dm.TryApplyJson("/", ref rInit, 16, out _));

        // A2UiValue exhaustive branches
        Assert.True(dm.TryGetValue("/arr", out A2UiValue vEmptyArr, out _));
        Assert.True(dm.TryGetValue("/arr2", out A2UiValue vArr, out _));
        Assert.True(dm.TryGetValue("/obj", out A2UiValue vEmptyObj, out _));
        Assert.True(dm.TryGetValue("/obj2", out A2UiValue vObj, out _));
        Assert.False(vEmptyArr.ToBoolean(dm));
        Assert.True(vArr.ToBoolean(dm));
        Assert.True(vEmptyObj.ToBoolean(dm));
        Assert.True(vObj.ToBoolean(dm));
        Assert.False(A2UiValue.EmptyString.ToBoolean(dm));
        Assert.False(A2UiValue.FromNumber(0).ToBoolean(dm));
        Assert.False(A2UiValue.FromString("not-a-num").TryGetNumber(out _));
        Assert.Equal("false", A2UiValue.False.ToDisplayString());
        Assert.Equal(string.Empty, A2UiValue.Null.ToDisplayString());
        Assert.Equal("[Array]", vArr.ToDisplayString());
        Assert.Equal("[Object]", vObj.ToDisplayString());
        Span<byte> utf8Scratch = stackalloc byte[32];
        Assert.True(A2UiValue.FromString("abc").TryFormatUtf8(utf8Scratch, out int w1) && w1 == 3);
        Assert.True(A2UiValue.True.TryFormatUtf8(utf8Scratch, out int w2) && w2 == 4);
        Assert.True(A2UiValue.False.TryFormatUtf8(utf8Scratch, out int w3) && w3 == 5);
        Assert.True(A2UiValue.FromNumber(42).TryFormatUtf8(utf8Scratch, out int w4) && w4 == 2);
        Assert.True(A2UiValue.Null.TryFormatUtf8(utf8Scratch, out int w5) && w5 == 0);
        Assert.False(A2UiValue.FromString("too-long").TryFormatUtf8(utf8Scratch.Slice(0, 2), out _));
        Assert.True(A2UiValue.True.Equals((object)A2UiValue.True));
        Assert.False(A2UiValue.True.Equals((object)"not-value"));
        Assert.True(A2UiValue.True == A2UiValue.FromBool(true));
        Assert.True(A2UiValue.True != A2UiValue.False);
        Assert.NotEqual(A2UiValue.FromString("a").GetHashCode(), A2UiValue.FromString("b").GetHashCode());

        // Validation & Logic functions exhaustive branches
        var catalog = A2UiCatalogRegistry.BasicDefault;
        var passive = new A2UiEvalContext(dm, catalog.Functions, A2UiLimits.Default, A2UiSurfaceOptions.Default, null, A2UiInvocationOrigin.PassiveExpression, 0);
        var active = new A2UiEvalContext(dm, catalog.Functions, A2UiLimits.Default, A2UiSurfaceOptions.Default, null, A2UiInvocationOrigin.UserGesture, 0);

        static A2UiFunctionResult Eval(string fn, A2UiNamedArg[] args, in A2UiEvalContext ctx) =>
            A2UiExpressionEvaluator.Evaluate(A2UiDynamicValue.FromCall(new A2UiFunctionCall(fn, null, args)), in ctx);

        // required across all kinds
        Assert.False(Eval("required", [new("value", A2UiDynamicValue.FromPath("/emptyStr"))], passive).Value.BoolValue);
        Assert.False(Eval("required", [new("value", A2UiDynamicValue.FromPath("/arr"))], passive).Value.BoolValue);
        Assert.True(Eval("required", [new("value", A2UiDynamicValue.FromPath("/arr2"))], passive).Value.BoolValue);
        Assert.True(Eval("required", [new("value", A2UiDynamicValue.FromPath("/obj"))], passive).Value.BoolValue);
        Assert.True(Eval("required", [new("value", A2UiDynamicValue.FromPath("/obj2"))], passive).Value.BoolValue);
        Assert.True(Eval("required", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(0)))], passive).Value.BoolValue);
        Assert.False(Eval("required", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.False))], passive).Value.BoolValue);
        Assert.True(Eval("required", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.True))], passive).Value.BoolValue);

        // length on string & array (min/max)
        Assert.False(Eval("length", [new("value", A2UiDynamicValue.FromPath("/str")), new("min", A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(5)))], passive).Value.BoolValue);
        Assert.False(Eval("length", [new("value", A2UiDynamicValue.FromPath("/str")), new("max", A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(1)))], passive).Value.BoolValue);
        Assert.True(Eval("length", [new("value", A2UiDynamicValue.FromPath("/arr2")), new("min", A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(2))), new("max", A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(3)))], passive).Value.BoolValue);

        // numeric min/max/non-numeric
        Assert.False(Eval("numeric", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("abc")))], passive).Value.BoolValue);
        Assert.False(Eval("numeric", [new("value", A2UiDynamicValue.FromPath("/num")), new("min", A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(10)))], passive).Value.BoolValue);
        Assert.False(Eval("numeric", [new("value", A2UiDynamicValue.FromPath("/num")), new("max", A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(2)))], passive).Value.BoolValue);

        // email edge cases
        Assert.False(Eval("email", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.EmptyString))], passive).Value.BoolValue);
        Assert.False(Eval("email", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("noat.com")))], passive).Value.BoolValue);
        Assert.False(Eval("email", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("a@nodot")))], passive).Value.BoolValue);

        // and / or / not with dynamic list & short-circuit
        var falseList = A2UiDynamicValue.FromDynamicList([A2UiDynamicValue.FromLiteral(A2UiValue.True), A2UiDynamicValue.FromLiteral(A2UiValue.False)]);
        var trueList = A2UiDynamicValue.FromDynamicList([A2UiDynamicValue.FromLiteral(A2UiValue.False), A2UiDynamicValue.FromLiteral(A2UiValue.True)]);
        Assert.False(Eval("and", [new("values", falseList)], passive).Value.BoolValue);
        Assert.True(Eval("or", [new("values", trueList)], passive).Value.BoolValue);
        Assert.True(Eval("not", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.False))], passive).Value.BoolValue);
        Assert.False(Eval("not", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.True))], passive).Value.BoolValue);

        // openUrl with blocked scheme & missing handler
        Assert.True(Eval("openUrl", [new("url", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("javascript:alert(1)")))], active).HasError);
        Assert.False(Eval("openUrl", [new("url", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("https://ravia.dev")))], active).Value.BoolValue);

        // Interactive render branches: Row/Column align/justify variants, template inside Column, static List,
        // TextArea + number TextField + DateTimeInput time edit + Markdown link click + @accessibility live/hidden + shorthand action
        var opened = new List<string>();
        var opts = new A2UiSurfaceOptions
        {
            TestIdPrefix = "x-",
            OpenUrlHandler = u =>
            {
                opened.Add(u.AbsoluteUri);
                return true;
            },
        };
        var session = new A2UiSession(options: opts);
        Assert.True(session.IngestMessage("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "s1",
            "dataModel": {
              "bio": "Line1",
              "num": 10,
              "when": "2026-12-07T08:00:00",
              "items": [{ "t": "T1" }, { "t": "T2" }]
            },
            "components": [
              { "id": "root", "component": "Column", "align": "start", "justify": "around", "children": ["r1", "r2", "col_tpl", "list_static", "img_icon", "img_sm", "img_lg", "img_hdr", "ic_obj", "ta", "tf_n", "dt_both", "md_link", "btn_short"] },
              { "id": "r1", "component": "Row", "align": "end", "justify": "evenly", "children": ["hidden_txt"], "@accessibility": { "label": "RowOne", "description": "Desc", "live": "polite" } },
              { "id": "r2", "component": "Row", "align": "stretch", "justify": "end", "children": ["assert_txt"] },
              { "id": "hidden_txt", "component": "Text", "text": "Hidden", "@accessibility": { "hidden": true } },
              { "id": "assert_txt", "component": "Text", "text": "Live", "@accessibility": { "live": "assertive" } },
              { "id": "col_tpl", "component": "Column", "children": { "componentId": "tpl_item", "path": "/items" } },
              { "id": "tpl_item", "component": "Text", "text": { "@path": "t" } },
              { "id": "list_static", "component": "List", "children": ["st1"] },
              { "id": "st1", "component": "Text", "text": "StaticRow" },
              { "id": "img_icon", "component": "Image", "url": "https://example.com/1.png", "variant": "icon", "fit": "fill" },
              { "id": "img_sm", "component": "Image", "url": "https://example.com/2.png", "variant": "smallFeature", "fit": "none" },
              { "id": "img_lg", "component": "Image", "url": "https://example.com/3.png", "variant": "largeFeature", "width": 120, "height": 80 },
              { "id": "img_hdr", "component": "Image", "url": "https://example.com/4.png", "variant": "header" },
              { "id": "ic_obj", "component": "Icon", "name": { "path": "M0 0 L10 10" }, "size": 24 },
              { "id": "ta", "component": "TextField", "variant": "longText", "label": "Bio", "value": { "@path": "/bio" } },
              { "id": "tf_n", "component": "TextField", "variant": "number", "label": "Count", "value": { "@path": "/num" } },
              { "id": "dt_both", "component": "DateTimeInput", "label": "When", "enableDate": true, "enableTime": true, "min": "2020-01-01", "max": "2030-12-31", "value": { "@path": "/when" } },
              { "id": "md_link", "component": "Text", "text": "[Visit Ravia](https://ravia-ui.dev/docs)" },
              { "id": "btn_short", "component": "Button", "child": "btn_short_t", "action": { "name": "quick", "userMessage": "Go!" } },
              { "id": "btn_short_t", "component": "Text", "text": "Quick" }
            ]
          }
        }
        """u8));

        var wrapper = new HostWrapper { Session = session, SurfaceId = "s1", Options = opts };
        using RaviaTestHost<HostWrapper> host = RaviaTestHost.Create(wrapper, new RaviaTestHostOptions { LogicalHeight = 1800f });

        Assert.NotNull(await host.FindByTextAsync("T1"));
        Assert.NotNull(await host.FindByTextAsync("StaticRow"));

        // Edit longText TextArea & number TextField
        await host.EnterTextAsync(UiTarget.ByKey("x-ta"), "Updated bio", clearExisting: true);
        await host.EnterTextAsync(UiTarget.ByKey("x-tf_n"), "42", clearExisting: true);
        Assert.True(session.TryGetSurface("s1", out A2UiSurfaceState? state));
        Assert.True(state!.DataModel.TryGetValue("/bio", out A2UiValue bioV, out _));
        Assert.Equal("Updated bio", bioV.StringValue);
        Assert.True(state.DataModel.TryGetValue("/num", out A2UiValue numV, out _));
        Assert.Equal(42.0, numV.NumberValue);

        // Tap shorthand button action and assert emitted event
        var quickMsgs = new List<A2UiClientMessage>();
        session.ClientMessageProduced += m => quickMsgs.Add(m);
        await host.TapAsync(UiTarget.ByKey("x-btn_short"));
        Assert.Contains(quickMsgs, m => m.Kind == A2UiClientMessageKind.Action && m.Name == "quick" && m.UserMessage == "Go!");
        // Tap Markdown link -> invokes OpenUrlHandler
        await host.TapAsync(UiTarget.ByKey("x-md_link"));
        Assert.Contains("https://ravia-ui.dev/docs", opened);
    }

    [Fact]
    public void ReviewRegression_QueueByteCap_ScalarNodeCap_OutOfRangeNumbers_AndAtomicRollbacks()
    {
        // 1. MaxPendingBytes aggregate cap & pre-copy capacity rejection + release on FlushPending
        var qLimits = new A2UiLimits { MaxPendingMessages = 512, MaxPendingBytes = 140 };
        var qSession = new A2UiSession(limits: qLimits);
        byte[] smallMsg = """{"version":"1.0","deleteSurface":{"surfaceId":"a"}}"""u8.ToArray(); // 51 B
        Assert.True(qSession.EnqueueMessage(smallMsg, out _));
        Assert.True(qSession.EnqueueMessage(smallMsg, out _));
        Assert.False(qSession.EnqueueMessage(smallMsg, out A2UiProtocolError bytesErr));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, bytesErr.Code);
        Assert.Equal(2, qSession.PendingMessageCount);

        // Large rejected payload must not allocate a full copy when queue is already full.
        byte[] largePayload = new byte[16 * 1024];
        Array.Fill(largePayload, (byte)' ');
        long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
        Assert.False(qSession.EnqueueMessage(largePayload, out _));
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
        Assert.True(allocDelta < 4096, $"Rejected EnqueueMessage copied payload ({allocDelta} B allocated).");

        Assert.Equal(2, qSession.FlushPending());
        Assert.True(qSession.EnqueueMessage(smallMsg, out _));
        qSession.FlushPending();

        // 2. MaxDataNodesPerSurface bounds scalar object properties & array items and reclaims on delete/replace
        var dm = new A2UiDataModel(maxNodes: 16); // root = 1, floor is 16
        Assert.Equal(1, dm.LiveNodeCount);
        for (int i = 0; i < 15; i++)
        {
            Assert.True(dm.TrySetScalar($"/k{i}", A2UiValue.FromNumber(i), out _));
        }

        Assert.Equal(16, dm.LiveNodeCount);

        // 16th scalar exceeds cap of 16
        Assert.False(dm.TrySetScalar("/overflow", A2UiValue.FromString("x"), out A2UiProtocolError capErr));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, capErr.Code);
        Assert.Equal(16, dm.LiveNodeCount);

        // Replacing an existing scalar keeps live count unchanged
        Assert.True(dm.TrySetScalar("/k0", A2UiValue.FromString("updated"), out _));
        Assert.Equal(16, dm.LiveNodeCount);

        // Deleting a scalar decrements live count and allows inserting /overflow
        Assert.True(dm.TrySetScalar("/k0", A2UiValue.Null, out _));
        Assert.Equal(15, dm.LiveNodeCount);
        Assert.True(dm.TrySetScalar("/overflow", A2UiValue.FromString("x"), out _));
        Assert.Equal(16, dm.LiveNodeCount);

        // Array scalar items also obey cap and decrement on delete/replace
        var arrDm = new A2UiDataModel(maxNodes: 16); // root=1, arr=1, 14 items=14 => 16
        var rArrOk = new Utf8JsonReader("[1,2,3,4,5,6,7,8,9,10,11,12,13,14]"u8);
        rArrOk.Read();
        Assert.True(arrDm.TryApplyJson("/nums", ref rArrOk, 16, out _));
        Assert.Equal(16, arrDm.LiveNodeCount);
        Assert.False(arrDm.TrySetScalar("/nums/-", A2UiValue.FromNumber(15), out A2UiProtocolError arrCapErr));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, arrCapErr.Code);
        Assert.True(arrDm.TrySetScalar("/nums/0", A2UiValue.Null, out _));
        Assert.Equal(15, arrDm.LiveNodeCount);
        Assert.True(arrDm.TrySetScalar("/nums/-", A2UiValue.FromNumber(15), out _));
        Assert.Equal(16, arrDm.LiveNodeCount);
        // Replacing array container with scalar reclaims subtree (arr + 14 items = -15, +1 scalar => live=2)
        Assert.True(arrDm.TrySetScalar("/nums", A2UiValue.FromNumber(99), out _));
        Assert.Equal(2, arrDm.LiveNodeCount);

        // 3. Out-of-range JSON numbers (1e400) return InvalidMessage cleanly instead of throwing FormatException
        var numSession = new A2UiSession();
        Assert.False(numSession.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"n1","dataModel":{"big":1e400},"components":[]}}"""u8, out A2UiProtocolError numErr1));
        Assert.Equal(A2UiErrorCode.InvalidMessage, numErr1.Code);
        Assert.False(numSession.TryGetSurface("n1", out _));

        Assert.True(numSession.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"n1","dataModel":{"x":1},"components":[{"id":"root","component":"Text","text":"ok"}]}}"""u8));
        Assert.False(numSession.IngestMessage("""{"version":"1.0","updateDataModel":{"surfaceId":"n1","path":"/x","value":1e400}}"""u8, out A2UiProtocolError numErr2));
        Assert.Equal(A2UiErrorCode.InvalidMessage, numErr2.Code);
        Assert.False(numSession.IngestMessage("""{"version":"1.0","updateComponents":{"surfaceId":"n1","components":[{"id":"s1","component":"Slider","min":1e400,"max":10}]}}"""u8, out A2UiProtocolError numErr3));
        Assert.Equal(A2UiErrorCode.InvalidMessage, numErr3.Code);
        Assert.False(numSession.IngestMessage("""{"version":"1.0","updateComponents":{"surfaceId":"n1","components":[{"id":"root","component":"Text","weight":1e400,"text":"ok"}]}}"""u8, out A2UiProtocolError numErr4));
        Assert.Equal(A2UiErrorCode.InvalidMessage, numErr4.Code);
        // Narrowing overflow: finite double > float.MaxValue (1e40) or > int.MaxValue (1e100) rejected cleanly
        Assert.False(numSession.IngestMessage("""{"version":"1.0","updateComponents":{"surfaceId":"n1","components":[{"id":"cp1","component":"ChoicePicker","maxAllowedSelections":1e100}]}}"""u8, out A2UiProtocolError numErr5));
        Assert.Equal(A2UiErrorCode.InvalidMessage, numErr5.Code);
        Assert.False(numSession.IngestMessage("""{"version":"1.0","updateComponents":{"surfaceId":"n1","components":[{"id":"im1","component":"Image","url":"https://example.com/a.png","width":1e40}]}}"""u8, out A2UiProtocolError numErr6));
        Assert.Equal(A2UiErrorCode.InvalidMessage, numErr6.Code);
        Assert.False(numSession.IngestMessage("""{"version":"1.0","updateComponents":{"surfaceId":"n1","components":[{"id":"rw1","component":"Row","gap":1e40,"children":[]}]}}"""u8, out A2UiProtocolError numErr7));
        Assert.Equal(A2UiErrorCode.InvalidMessage, numErr7.Code);
        Assert.False(numSession.IngestMessage("""{"version":"1.0","updateComponents":{"surfaceId":"n1","components":[{"id":"root","component":"Text","weight":1e40,"text":"ok"}]}}"""u8, out A2UiProtocolError numErr8));
        Assert.Equal(A2UiErrorCode.InvalidMessage, numErr8.Code);

        // 4. Atomic updateComponents: failure on a later component leaves earlier entries completely unmutated
        var compSession = new A2UiSession(limits: new A2UiLimits { MaxComponentsPerSurface = 3 });
        Assert.True(compSession.IngestMessage("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "c1",
            "components": [
              { "id": "root", "component": "Column", "children": ["t1"] },
              { "id": "t1", "component": "Text", "text": "Original" }
            ]
          }
        }
        """u8));
        Assert.True(compSession.TryGetSurface("c1", out A2UiSurfaceState? c1));
        uint vBefore = c1!.Version;
        Assert.True(c1.TryGetComponentSlot("t1", out int t1Slot));
        uint t1VerBefore = c1.GetComponentBySlot(t1Slot).Version;

        // Batch mutates t1 and adds t2 + t3 (total 4 > limit 3) -> entire batch must fail atomically
        Assert.False(compSession.IngestMessage("""
        {
          "version": "1.0",
          "updateComponents": {
            "surfaceId": "c1",
            "components": [
              { "id": "t1", "component": "Text", "text": "Mutated" },
              { "id": "t2", "component": "Text", "text": "Two" },
              { "id": "t3", "component": "Text", "text": "Three" }
            ]
          }
        }
        """u8, out A2UiProtocolError compCapErr));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, compCapErr.Code);
        Assert.Equal(2, c1.ComponentCount);
        Assert.Equal(vBefore, c1.Version);
        Assert.Equal(t1VerBefore, c1.GetComponentBySlot(t1Slot).Version);
        Assert.Equal("Original", ((A2UiTextProps)c1.GetComponentBySlot(t1Slot).Props).Text.Literal.StringValue);
        Assert.False(c1.TryGetComponentSlot("t2", out _));

        // Batch with malformed 2nd entry must also leave 1st entry untouched
        Assert.False(compSession.IngestMessage("""
        {
          "version": "1.0",
          "updateComponents": {
            "surfaceId": "c1",
            "components": [
              { "id": "t1", "component": "Text", "text": "Mutated2" },
              { "id": "bad_only_id" }
            ]
          }
        }
        """u8, out A2UiProtocolError badCompErr));
        Assert.Equal(A2UiErrorCode.SchemaViolation, badCompErr.Code);
        Assert.Equal("Original", ((A2UiTextProps)c1.GetComponentBySlot(t1Slot).Props).Text.Literal.StringValue);

        // 5. Atomic data-model vivification rollback on failure (missing path & overwritten scalar anchor)
        var vDm = new A2UiDataModel(maxNodes: 16); // root = 1, fill 13 scalars => live = 14 (2 slots left)
        for (int i = 0; i < 13; i++)
        {
            Assert.True(vDm.TrySetScalar($"/f{i}", A2UiValue.FromNumber(i), out _));
        }

        Assert.Equal(14, vDm.LiveNodeCount);
        var rVal = new Utf8JsonReader("42"u8);
        rVal.Read();
        Assert.False(vDm.TryApplyJson("/a/b/c/d", ref rVal, 16, out A2UiProtocolError vivErr));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, vivErr.Code);
        Assert.Equal(14, vDm.LiveNodeCount);
        Assert.False(vDm.TryGetValue("/a", out _, out _));

        // Overwriting existing scalar anchor /a with vivified containers rolls back to original scalar on leaf limit hit
        Assert.True(vDm.TrySetScalar("/a", A2UiValue.FromString("keep"), out _));
        Assert.Equal(15, vDm.LiveNodeCount);
        Assert.False(vDm.TrySetScalar("/a/b/c", A2UiValue.FromNumber(7), out A2UiProtocolError vivErr2));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, vivErr2.Code);
        Assert.Equal(15, vDm.LiveNodeCount);
        Assert.True(vDm.TryGetValue("/a", out A2UiValue kept, out _));
        Assert.Equal("keep", kept.StringValue);

        // Vivified path also rolls back when JSON value fails (1e400)
        Assert.True(vDm.TrySetScalar("/f0", A2UiValue.Null, out _)); // live = 14 so /p vivifies cleanly before 1e400 fails
        Assert.Equal(14, vDm.LiveNodeCount);
        var rBadNum = new Utf8JsonReader("1e400"u8);
        rBadNum.Read();
        Assert.False(vDm.TryApplyJson("/p/q", ref rBadNum, 16, out A2UiProtocolError vivNumErr));
        Assert.Equal(A2UiErrorCode.InvalidMessage, vivNumErr.Code);
        Assert.Equal(14, vDm.LiveNodeCount);
        Assert.False(vDm.TryGetValue("/p", out _, out _));

        // 6. MaxActiveSurfaces bounds unique surfaces while allowing updates to existing surfaces and reuse after delete
        var surfSession = new A2UiSession(limits: new A2UiLimits { MaxActiveSurfaces = 2 });
        Assert.True(surfSession.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"s1","components":[]}}"""u8));
        Assert.True(surfSession.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"s2","components":[]}}"""u8));
        Assert.False(surfSession.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"s3","components":[]}}"""u8, out A2UiProtocolError surfCapErr));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, surfCapErr.Code);
        Assert.False(surfSession.TryGetSurface("s3", out _));
        // Updating/replacing an existing surface ID succeeds even at capacity
        Assert.True(surfSession.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"s1","dataModel":{"ok":true},"components":[]}}"""u8));
        Assert.True(surfSession.IngestMessage("""{"version":"1.0","deleteSurface":{"surfaceId":"s2"}}"""u8));
        Assert.True(surfSession.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"s3","components":[]}}"""u8));

        // 7. Dynamic numeric narrowing guards in A2UiRenderContext reject out-of-range values cleanly
        Assert.True(surfSession.TryGetSurface("s1", out A2UiSurfaceState? s1));
        var dummyRecord = new A2UiComponentRecord(0, "d", A2UiConstants.BasicCatalogId, "Text", A2UiBasicComponentKind.Text, null, A2UiEmptyProps.Instance, null, default, null, 1u);
        var dummySurface = new A2UiSurface();
        var dummyCache = new A2UiRenderSlotCache();
        var renderCtx = new A2UiRenderContext(dummySurface, s1!, dummyRecord, A2UiSurfaceOptions.Default, dummyCache, dummyCache.GetOrCreate(0), default, 1u, null, 0, true);

        A2UiDynamicValue huge = A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(1e100));
        A2UiDynamicValue hugeFloat = A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(1e40));
        A2UiDynamicValue edgeLong = A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(9223372036854775808d));
        A2UiDynamicValue okNum = A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(42.4));

        Assert.Equal(-7, renderCtx.ResolveInt(in huge, fallback: -7));
        Assert.Null(renderCtx.ResolveNullableInt(in huge));
        Assert.Equal(42, renderCtx.ResolveInt(in okNum));
        Assert.Equal(42, renderCtx.ResolveNullableInt(in okNum));

        Assert.Equal(-9L, renderCtx.ResolveLong(in huge, fallback: -9L));
        Assert.Equal(-9L, renderCtx.ResolveLong(in edgeLong, fallback: -9L));
        Assert.Null(renderCtx.ResolveNullableLong(in edgeLong));
        Assert.Equal(42L, renderCtx.ResolveLong(in okNum));
        Assert.Equal(42L, renderCtx.ResolveNullableLong(in okNum));

        Assert.Equal(3.5f, renderCtx.ResolveFloat(in hugeFloat, fallback: 3.5f));
        Assert.Null(renderCtx.ResolveNullableFloat(in hugeFloat));
        Assert.Equal(42.4f, renderCtx.ResolveFloat(in okNum), 2);
        Assert.Equal(42.4f, renderCtx.ResolveNullableFloat(in okNum)!.Value, 2);

        // 8. Root '/' replacement succeeds at capacity (e.g. shrinking to {}) and stays atomic on oversized replacement
        var fullDm = new A2UiDataModel(maxNodes: 16);
        for (int i = 0; i < 15; i++)
        {
            Assert.True(fullDm.TrySetScalar($"/k{i}", A2UiValue.FromNumber(i), out _));
        }

        Assert.Equal(16, fullDm.LiveNodeCount);

        // Oversized replacement (17 nodes > 16) fails atomically without mutating fullDm
        var rTooBig = new Utf8JsonReader("""{"a0":0,"a1":1,"a2":2,"a3":3,"a4":4,"a5":5,"a6":6,"a7":7,"a8":8,"a9":9,"a10":10,"a11":11,"a12":12,"a13":13,"a14":14,"a15":15}"""u8);
        rTooBig.Read();
        Assert.False(fullDm.TryApplyJson("/", ref rTooBig, 16, out A2UiProtocolError rootBigErr));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, rootBigErr.Code);
        Assert.Equal(16, fullDm.LiveNodeCount);
        Assert.True(fullDm.TryGetValue("/k0", out A2UiValue k0Still, out _));
        Assert.Equal(0d, k0Still.NumberValue);

        // Replacing full 16-node root with {} succeeds and shrinks LiveNodeCount to 1
        var rEmpty = new Utf8JsonReader("{}"u8);
        rEmpty.Read();
        Assert.True(fullDm.TryApplyJson("/", ref rEmpty, 16, out _));
        Assert.Equal(1, fullDm.LiveNodeCount);
        Assert.False(fullDm.TryGetValue("/k0", out _, out _));
    }
}
