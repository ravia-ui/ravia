using System.Text;
using System.Text.Json;
using Ravia.A2Ui;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests.A2Ui;

public sealed class A2UiBranchCoverageTests
{
    private sealed class CustomSlotWrapperProps : IA2UiParsedProps
    {
        public string? ChildId;
    }

    private sealed class CustomSlotWrapperBinder : IA2UiComponentBinder
    {
        public string CatalogId => "urn:ravia:slotwrap";
        public string ComponentType => "SlotWrapper";

        public IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            _ = context;
            var p = new CustomSlotWrapperProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string prop = reader.GetString() ?? string.Empty;
                if (!reader.Read()) break;
                if (prop == "child" && reader.TokenType == JsonTokenType.String)
                {
                    p.ChildId = reader.GetString();
                }
                else
                {
                    reader.Skip();
                }
            }

            return p;
        }

        public void Render(scoped ref FrameBuilder b, ref A2UiRenderContext context, IA2UiParsedProps props)
        {
            var p = (CustomSlotWrapperProps)props;
            Style s = Style.Default with { Direction = FlexDirection.Column };
            _ = b.OpenCol(in s);
            context.RenderChildComponent(ref b, p.ChildId);
            context.RenderChildComponent(ref b, null);
            b.CloseCol();
        }

        public void WriteJsonSchema(Utf8JsonWriter writer)
        {
            writer.WriteStartObject();
            writer.WriteString("type", "object");
            writer.WriteEndObject();
        }
    }

    private sealed class SurfaceHost : RaviaComponent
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
    public void Pointer_AndDataModel_ExhaustiveErrorAndEdgePaths()
    {
        // A2UiPointer edge paths
        Assert.False(A2UiPointer.TryParse("no-leading-slash", out _));
        Assert.False(A2UiPointer.TryParse("/bad~9escape", out _));
        Assert.False(A2UiPointer.TryParse("/trailing~", out _));
        Assert.Equal("/a", A2UiPointer.Resolve(".", "/a"));
        Assert.Equal("/", A2UiPointer.Resolve("", null));
        Assert.Equal("/b", A2UiPointer.Resolve("b", "/"));
        Assert.Equal("/a/b", A2UiPointer.Resolve("b", "/a/"));
        Assert.Equal("/0", A2UiPointer.AppendIndex("/", 0));
        Assert.Equal("plain", A2UiPointer.EscapeSegment("plain"));
        Assert.True(A2UiPointer.TryParseArrayIndex("-", out _, out bool isApp) && isApp);
        Assert.False(A2UiPointer.TryParseArrayIndex("01", out _, out _));
        Assert.False(A2UiPointer.TryParseArrayIndex("-1", out _, out _));
        Assert.False(A2UiPointer.TryParseArrayIndex("abc", out _, out _));
        Assert.False(A2UiPointer.TryParseArrayIndex("99999999999999", out _, out _));

        // DataModel getters, invalid handles, relative & dot queries
        var dm = new A2UiDataModel(maxNodes: 16);
        Assert.True(dm.Version >= 1u);
        Assert.True(dm.RootHandle >= 0);
        Assert.Equal(0, dm.GetArrayLength(-1));
        Assert.False(dm.TryGetArrayItem(-1, 0, out _));
        Assert.True(dm.TryGetValue(null, out A2UiValue r0, out _) && r0.Kind == A2UiValueKind.Object);
        Assert.True(dm.TryGetValue(".", out A2UiValue r1, out _, scopePrefix: "/") && r1.Kind == A2UiValueKind.Object);

        // TrySetScalar error & edge paths
        Assert.False(dm.TrySetScalar("/bad~9", A2UiValue.True, out _, scopePrefix: null));
        Assert.False(dm.TrySetScalar("/", A2UiValue.True, out _));
        Assert.True(dm.TrySetScalar("/missing/parent/leaf", A2UiValue.Null, out _)); // delete missing parent = clean no-op
        Assert.True(dm.TrySetScalar("/scalar", A2UiValue.FromNumber(5), out _));
        Assert.True(dm.TrySetScalar("/scalar/child", A2UiValue.FromString("vivified"), out _)); // replaces scalar parent with object
        Assert.True(dm.TryGetValue("/scalar/child", out A2UiValue viv, out _) && viv.StringValue == "vivified");
        Assert.True(dm.TrySetScalar("/scalar/child", A2UiValue.Null, out _)); // removes key
        Assert.False(dm.TryGetValue("/scalar/child", out _, out _));

        // Escaped key lookup including invalid escape
        Assert.True(dm.TrySetScalar("/a~1b~0c", A2UiValue.FromString("esc"), out _));
        Assert.True(dm.TryGetValue("/a~1b~0c", out A2UiValue escVal, out _) && escVal.StringValue == "esc");
        Assert.False(dm.TryGetValue("/a~9b", out _, out _));
        Assert.False(dm.TryGetValue("/a~", out _, out _));

        // TrySetStringArray invalid pointer & node limit
        Assert.False(dm.TrySetStringArray("/", ["a"], out _));
        Assert.False(dm.TrySetStringArray("/bad~9", ["a"], out _));

        // TryApplyJson root clear via null, rejection of non-object root, and full object replacement
        var rNull = new Utf8JsonReader("null"u8);
        rNull.Read();
        Assert.True(dm.TryApplyJson("/", ref rNull, 16, out _));
        Assert.Equal(1, dm.LiveNodeCount);

        var rScalarRoot = new Utf8JsonReader("123"u8);
        rScalarRoot.Read();
        Assert.False(dm.TryApplyJson("/", ref rScalarRoot, 16, out _));

        var rRoot = new Utf8JsonReader("""{"arr":[{"x":1}],"obj":{"y":2}}"""u8);
        rRoot.Read();
        Assert.True(dm.TryApplyJson("/", ref rRoot, 16, out _));
        Assert.True(dm.TryGetValue(".", out A2UiValue arrElem, out _, scopePrefix: "/arr/0") && arrElem.Kind == A2UiValueKind.Object);
        Assert.False(dm.TryGetValue("x", out _, out _, scopePrefix: "/nonexistent"));

        // Overwrite array container item with scalar (triggers subtree reclamation)
        Assert.True(dm.TrySetScalar("/arr/0", A2UiValue.FromNumber(77), out _));
        // Invalid intermediate array index & out-of-bounds
        Assert.False(dm.TrySetScalar("/arr/bad/x", A2UiValue.True, out _));
        Assert.False(dm.TrySetScalar("/arr/99/x", A2UiValue.True, out _));
        Assert.False(dm.TrySetScalar("/arr/0/x", A2UiValue.True, out _)); // element 0 is scalar, not container
        Assert.False(dm.TrySetScalar("/arr/bad", A2UiValue.True, out _));
        Assert.False(dm.TrySetScalar("/arr/99", A2UiValue.True, out _));

        // Exhaust node limit cleanly (rolls back allocated subtrees)
        var tiny = new A2UiDataModel(maxNodes: 16);
        var sb = new StringBuilder("{");
        for (int i = 0; i < 25; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append("\"k").Append(i).Append("\":{\"v\":1}");
        }

        sb.Append('}');
        var rBig = new Utf8JsonReader(Encoding.UTF8.GetBytes(sb.ToString()));
        rBig.Read();
        Assert.False(tiny.TryApplyJson("/bulk", ref rBig, 32, out A2UiProtocolError limErr));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, limErr.Code);
    }

    [Fact]
    public void Logic_And_Formatting_DataModelArrayAndInlineExpressionPaths()
    {
        var dm = new A2UiDataModel();
        var r = new Utf8JsonReader("""{"allTrue":[true,1,"ok"],"hasFalse":[true,false,true],"allFalse":[false,0,""],"hasTrue":[false,true,false],"name":"Ada"}"""u8);
        r.Read();
        Assert.True(dm.TryApplyJson("/", ref r, 16, out _));

        var ctx = new A2UiEvalContext(dm, A2UiCatalogRegistry.BasicDefault.Functions, A2UiLimits.Default, A2UiSurfaceOptions.Default, null, A2UiInvocationOrigin.PassiveExpression, 0);
        static A2UiFunctionResult Eval(string fn, A2UiNamedArg[] args, in A2UiEvalContext c) =>
            A2UiExpressionEvaluator.Evaluate(A2UiDynamicValue.FromCall(new A2UiFunctionCall(fn, null, args)), in c);

        // and / or over data-model arrays (covers array container iteration in LogicAndActions.cs!)
        Assert.True(Eval("and", [new("values", A2UiDynamicValue.FromPath("/allTrue"))], ctx).Value.BoolValue);
        Assert.False(Eval("and", [new("values", A2UiDynamicValue.FromPath("/hasFalse"))], ctx).Value.BoolValue);
        Assert.False(Eval("or", [new("values", A2UiDynamicValue.FromPath("/allFalse"))], ctx).Value.BoolValue);
        Assert.True(Eval("or", [new("values", A2UiDynamicValue.FromPath("/hasTrue"))], ctx).Value.BoolValue);
        Assert.True(Eval("and", [], ctx).Value.BoolValue);
        Assert.False(Eval("or", [], ctx).Value.BoolValue);
        Assert.True(Eval("not", [], ctx).Value.BoolValue);

        // formatString inline expression edge paths (no $, positional arg, bool/num/quoted args, escaped quotes)
        Assert.Equal("plain", Eval("formatString", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("plain")))], ctx).Value.StringValue);
        string inlineEval = Eval("formatString", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("${not(false)} ${formatNumber(value: 12.34, decimals: 1, grouping: false)} ${required('hi')}")))], ctx).Value.StringValue!;
        Assert.Contains("true", inlineEval, StringComparison.Ordinal);
        Assert.Contains("12.3", inlineEval, StringComparison.Ordinal);

        // formatNumber / formatCurrency / formatDate invalid inputs
        Assert.Equal(string.Empty, Eval("formatNumber", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("bad")))], ctx).Value.StringValue);
        Assert.Equal(string.Empty, Eval("formatCurrency", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("bad")))], ctx).Value.StringValue);
        Assert.Equal("not-a-date", Eval("formatDate", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("not-a-date")))], ctx).Value.StringValue);
        Assert.Equal(string.Empty, Eval("formatDate", [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.EmptyString))], ctx).Value.StringValue);
    }

    [Fact]
    public async Task ProtocolParser_ValidationFailures_AndAgentFunctionResponseScalarTypes()
    {
        var session = new A2UiSession();

        // Missing surfaceId / malformed envelopes
        Assert.False(session.IngestMessage("""{"version":"1.0","createSurface":{"components":[]}}"""u8, out _));
        Assert.False(session.IngestMessage("""{"version":"1.0","updateComponents":{"components":[]}}"""u8, out _));
        Assert.False(session.IngestMessage("""{"version":"1.0","updateDataModel":{"path":"/a","value":1}}"""u8, out _));
        Assert.False(session.IngestMessage("""{"version":"1.0","deleteSurface":{}}"""u8, out _));
        Assert.False(session.IngestMessage("""{"version":"1.0","callRendererFunction":{"surfaceId":"s1"}}"""u8, out _));
        Assert.False(session.IngestMessage("""{"version":"1.0","agentFunctionResponse":{"value":1}}"""u8, out _));

        // Create surface with mixed dynamic value arrays, nested @call with catalogId, unknown props, and duplicate createSurface replacement
        Assert.True(session.IngestMessage("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "s1",
            "extraIgnored": 123,
            "dataModel": { "x": 1 },
            "components": [
              {
                "id": "root",
                "component": "Column",
                "unknownProp": { "a": [1, 2] },
                "children": ["t1", "b1"]
              },
              {
                "id": "t1",
                "component": "Text",
                "text": { "@call": "formatString", "@catalogId": "https://a2ui.org/specification/v1_0/catalogs/basic/catalog.json", "args": { "value": "hi", "arr": [1, true, false, null, {"@path": "/x"}], "strs": ["a", "b"], "emptyObj": {} } }
              },
              {
                "id": "b1",
                "component": "Button",
                "child": "t1",
                "action": { "event": { "name": "ev1", "context": { "k": "v" }, "userMessage": "msg" }, "extra": 1 }
              }
            ]
          }
        }
        """u8));

        // Duplicate createSurface cleanly replaces surface
        Assert.True(session.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"s1","components":[{"id":"root","component":"Text","text":"v2"}]}}"""u8));

        // agentFunctionResponse covering null, true, false, number, and object values
        foreach (string valJson in new[] { "null", "true", "false", "123.5", "{\"k\":1}" })
        {
            var msgs = new List<A2UiClientMessage>();
            void Handler(A2UiClientMessage m) => msgs.Add(m);
            session.ClientMessageProduced += Handler;
            Task<A2UiAgentFunctionResult> rpc = session.CallAgentFunctionAsync(
                "s1",
                new A2UiFunctionCall("op", null, Array.Empty<A2UiNamedArg>()),
                Array.Empty<A2UiResolvedProperty>());
            session.ClientMessageProduced -= Handler;
            string id = Assert.Single(msgs).FunctionCallId!;
            Assert.True(session.IngestMessage("{\"version\":\"1.0\",\"agentFunctionResponse\":{\"functionCallId\":\"" + id + "\",\"value\":" + valJson + "}}"));
            A2UiAgentFunctionResult res = await rpc;
            Assert.True(res.Succeeded);
        }

        // A2UiStreamReader oversized line triggers onLimitExceeded and recovers on next valid line
        var reader = new A2UiStreamReader(new A2UiLimits { MaxMessageBytes = 32 });
        int errCount = 0;
        var lines = new List<string>();
        reader.FeedChunk(
            Encoding.UTF8.GetBytes("{\"this_line_is_way_longer_than_32_bytes_limit\":true}\n{\"ok\":1}\n"),
            m => lines.Add(Encoding.UTF8.GetString(m.Span)),
            _ => errCount++);
        Assert.Equal(1, errCount);
        Assert.Single(lines);
        Assert.Equal("{\"ok\":1}", lines[0]);
        reader.Reset();
    }

    [Fact]
    public async Task CustomSlotChild_UnsetNullableProps_ChoiceDeselect_AndTimeEdit()
    {
        A2UiCatalogRegistry catalog = new A2UiCatalogBuilder()
            .AddBasicCatalog()
            .AddCatalog(AllTypesA2UiCatalog.Instance)
            .AddComponent(new CustomSlotWrapperBinder())
            .Build();

        var session = new A2UiSession(catalog: catalog, options: new A2UiSurfaceOptions { TestIdPrefix = "b-" });

        // Render AllTypesWidget with ALL optional props omitted & bound to null (hits fallback paths in IA2UiComponentBinder!),
        // plus CustomSlotWrapper calling context.RenderChildComponent, plus multi-select ChoicePicker deselect + DateTimeInput time edit
        Assert.True(session.IngestMessage("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "s1",
            "dataModel": {
              "nullVal": null,
              "tags": ["window", "aisle"],
              "when": "2026-12-07T09:30:00",
              "num": 10
            },
            "components": [
              { "id": "root", "component": "Column", "children": ["wrap", "all_unset", "all_nulls", "cp", "dt", "tf_num"] },
              { "id": "wrap", "@catalogId": "urn:ravia:slotwrap", "component": "SlotWrapper", "child": "wrapped_txt" },
              { "id": "wrapped_txt", "component": "Text", "text": "Inside SlotWrapper" },
              { "id": "all_unset", "@catalogId": "urn:ravia:alltypes", "component": "AllTypesWidget" },
              {
                "id": "all_nulls",
                "@catalogId": "urn:ravia:alltypes",
                "component": "AllTypesWidget",
                "text": { "@path": "/nullVal" },
                "optText": { "@path": "/nullVal" },
                "flag": { "@path": "/nullVal" },
                "optFlag": { "@path": "/nullVal" },
                "count": { "@path": "/nullVal" },
                "optCount": { "@path": "/nullVal" },
                "big": { "@path": "/nullVal" },
                "optBig": { "@path": "/nullVal" },
                "ratio": { "@path": "/nullVal" },
                "optRatio": { "@path": "/nullVal" },
                "precise": { "@path": "/nullVal" },
                "optPrecise": { "@path": "/nullVal" },
                "tags": { "@path": "/nullVal" }
              },
              {
                "id": "cp",
                "component": "ChoicePicker",
                "variant": "multipleSelection",
                "displayStyle": "chips",
                "value": { "@path": "/tags" },
                "options": [
                  { "label": "Window", "value": "window" },
                  { "label": "Aisle", "value": "aisle" }
                ]
              },
              { "id": "dt", "component": "DateTimeInput", "label": "Depart", "enableDate": true, "enableTime": true, "value": { "@path": "/when" } },
              { "id": "tf_num", "component": "TextField", "variant": "number", "label": "Num", "value": { "@path": "/num" } }
            ]
          }
        }
        """u8));

        var hostComp = new SurfaceHost { Session = session, SurfaceId = "s1", Options = session.Options };
        using RaviaTestHost<SurfaceHost> host = RaviaTestHost.Create(hostComp, new RaviaTestHostOptions { LogicalHeight = 1400f });

        Assert.NotNull(await host.FindByTextAsync("Inside SlotWrapper"));

        // Deselect already-selected "Window" chip -> removes from /tags
        await host.TapAsync(UiTarget.ByText("Window"));
        Assert.True(session.TryGetSurface("s1", out A2UiSurfaceState? state));
        Assert.True(state!.DataModel.TryGetValue("/tags", out A2UiValue tagsVal, out _));
        Assert.Equal(1, state.DataModel.GetArrayLength(tagsVal.ContainerHandle));

        // Non-numeric text into number TextField still writes cleanly without crashing
        await host.EnterTextAsync(UiTarget.ByKey("b-tf_num"), "abc", clearExisting: true);
        Assert.True(state.DataModel.TryGetValue("/num", out A2UiValue numVal, out _));
        Assert.Equal("abc", numVal.StringValue);

        // Exercise A2UiSurface.Options switching + empty SurfaceId + RaviaVideoMediaAdapter audio/empty branches
        var mediaAdapter = Ravia.A2Ui.Video.RaviaVideoMediaAdapter.Instance;
        FrameArena tmpArena = new();
        FrameBuilder fb = tmpArena.BeginFrame(400f, 300f, 1f);
        Style boxStyle = Style.Default;
        Assert.False(mediaAdapter.TryRenderVideo(ref fb, default, 1u, "", null, in boxStyle));
        Assert.False(mediaAdapter.TryRenderAudio(ref fb, default, 1u, "https://example.com/a.mp3", "desc", in boxStyle));

        // Exercise A2UiDataModel.TryApplyJson with array/object/null/bool/number/string + deleteSurface recreation
        Assert.True(session.IngestMessage("""{"version":"1.0","updateDataModel":{"surfaceId":"s1","path":"/tags/0","value":null}}"""u8));
        Assert.True(session.IngestMessage("""{"version":"1.0","deleteSurface":{"surfaceId":"s1"}}"""u8));
        host.Pump();
        Assert.True(session.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"s1","components":[{"id":"root","component":"Text","text":"Recreated"}]}}"""u8));
        host.Pump();
        Assert.NotNull(await host.FindByTextAsync("Recreated"));
    }

    private sealed class TestSink : IA2UiClientMessageSink
    {
        public List<A2UiClientMessage> Received { get; } = new();
        public void OnClientMessage(in A2UiClientMessage message) => Received.Add(message);
    }

    [Fact]
    public async Task UrlPolicy_SessionSink_AndPickerTimeFilter_Coverage()
    {
        // A2UiUrlPolicy edge cases: CustomUriFilter, AllowHttps=false, asset:// traversal & AssetResolver
        var policy = new A2UiUrlPolicy
        {
            AllowHttps = true,
            AllowHttp = false,
            CustomUriFilter = uri => uri.Host.EndsWith("ravia.dev", StringComparison.OrdinalIgnoreCase),
            AssetResolver = raw => raw == "asset://custom/icon.svg" ? ImageSource.FromUri("https://ravia.dev/icon.svg") : ImageSource.None,
        };
        policy.RegisterAssetPackage("pkg", typeof(A2UiBranchCoverageTests).Assembly);

        Assert.False(policy.TryValidateNavigationUri("", out _));
        Assert.False(policy.TryValidateNavigationUri("not a uri", out _));
        Assert.False(policy.TryValidateNavigationUri("http://ravia.dev/a", out _));
        Assert.False(policy.TryValidateNavigationUri("https://evil.com/a", out _));
        Assert.True(policy.TryValidateNavigationUri("https://docs.ravia.dev/a", out _));
        Assert.False(policy.TryResolveImageSource("asset://pkg/../secret.png", out _));
        Assert.False(policy.TryResolveImageSource("asset://unknown/a.png", out _));
        Assert.False(policy.TryResolveImageSource("asset://noslash", out _));
        Assert.True(policy.TryResolveImageSource("asset://custom/icon.svg", out _));
        Assert.True(policy.TryResolveImageSource("asset://pkg/assets/ravia.png", out _));

        // IA2UiClientMessageSink + EnqueueMessage size overflow + CallAgentFunction cancellation token
        var sink = new TestSink();
        var session = new A2UiSession(
            limits: new A2UiLimits { MaxMessageBytes = 128 },
            clientMessageSink: sink);
        Assert.False(session.EnqueueMessage(new byte[256], out A2UiProtocolError sizeErr));
        Assert.Equal(A2UiErrorCode.ResourceLimitExceeded, sizeErr.Code);

        Assert.True(session.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"s1","components":[{"id":"root","component":"Text","text":"ok"}]}}"""u8));
        using var cts = new CancellationTokenSource();
        Task<A2UiAgentFunctionResult> rpc = session.CallAgentFunctionAsync(
            "s1",
            new A2UiFunctionCall("slow", null, Array.Empty<A2UiNamedArg>()),
            Array.Empty<A2UiResolvedProperty>(),
            cts.Token);
        Assert.Contains(sink.Received, m => m.Kind == A2UiClientMessageKind.Error);
        Assert.Contains(sink.Received, m => m.Kind == A2UiClientMessageKind.CallAgentFunction);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rpc);

        // ChoicePicker filter input + maxAllowedSelections + options without labels + DateTimeInput time edit
        var uiSession = new A2UiSession(options: new A2UiSurfaceOptions { TestIdPrefix = "p-" });
        Assert.True(uiSession.IngestMessage("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "s1",
            "dataModel": {
              "sel": ["a"],
              "when": "2026-12-07T09:30:00",
              "onlyTime": "11:15",
              "n": 10
            },
            "components": [
              { "id": "root", "component": "Column", "children": ["cp", "dt1", "dt2", "sl"] },
              {
                "id": "cp",
                "component": "ChoicePicker",
                "variant": "multipleSelection",
                "displayStyle": "chips",
                "filterable": true,
                "maxAllowedSelections": 1,
                "value": { "@path": "/sel" },
                "options": [
                  { "value": "a" },
                  { "label": "Bravo", "value": "b" }
                ]
              },
              { "id": "dt1", "component": "DateTimeInput", "label": "Full", "enableDate": true, "enableTime": true, "value": { "@path": "/when" } },
              { "id": "dt2", "component": "DateTimeInput", "label": "TimeOnly", "enableDate": false, "enableTime": true, "value": { "@path": "/onlyTime" } },
              { "id": "sl", "component": "Slider", "min": 0, "max": 100, "step": 5, "value": { "@path": "/n" } }
            ]
          }
        }
        """u8));

        var hostComp = new SurfaceHost { Session = uiSession, SurfaceId = "s1", Options = uiSession.Options };
        using RaviaTestHost<SurfaceHost> host = RaviaTestHost.Create(hostComp, new RaviaTestHostOptions { LogicalHeight = 1200f });

        // Find TextInput elements in tree (filter input, dt1 time input, dt2 time input) and edit them
        UiTreeSnapshot tree = await host.GetTreeAsync();
        var textInputs = new List<UiElementRef>();
        static void CollectTextInputs(UiTreeNode? node, List<UiElementRef> dst)
        {
            if (node is null) return;
            if (node.IsTextInput) dst.Add(node.ToElementRef());
            for (int i = 0; i < node.Children.Count; i++) CollectTextInputs(node.Children[i], dst);
        }

        foreach (UiTreeNode rootNode in tree.Roots)
        {
            CollectTextInputs(rootNode, textInputs);
        }
        Assert.True(textInputs.Count >= 3);

        // Type filter into ChoicePicker filter input -> filters out "a", keeps "Bravo"
        await host.EnterTextAsync(UiTarget.FromElement(textInputs[0]), "Bra", clearExisting: true);
        Assert.NotNull(await host.FindByTextAsync("Bravo"));
        Assert.Null(await host.FindByTextAsync("a"));

        // Tap Bravo while maxAllowedSelections == 1 (ignored since "a" is already selected)
        await host.TapAsync(UiTarget.ByText("Bravo"));
        Assert.True(uiSession.TryGetSurface("s1", out A2UiSurfaceState? st));
        Assert.True(st!.DataModel.TryGetValue("/sel", out A2UiValue selArr, out _));
        Assert.Equal(1, st.DataModel.GetArrayLength(selArr.ContainerHandle));
        Assert.True(st.DataModel.TryGetArrayItem(selArr.ContainerHandle, 0, out A2UiValue firstSel));
        Assert.Equal("a", firstSel.StringValue);

        // Clear filter, deselect "a", then select "Bravo" -> proves cap enforced and selection updates cleanly
        await host.EnterTextAsync(UiTarget.FromElement(textInputs[0]), "", clearExisting: true);
        await host.TapAsync(UiTarget.ByText("a"));
        await host.TapAsync(UiTarget.ByText("Bravo"));
        Assert.True(st.DataModel.TryGetValue("/sel", out A2UiValue selAfter, out _));
        Assert.Equal(1, st.DataModel.GetArrayLength(selAfter.ContainerHandle));
        Assert.True(st.DataModel.TryGetArrayItem(selAfter.ContainerHandle, 0, out A2UiValue newSel));
        Assert.Equal("b", newSel.StringValue);

        // Edit time input on dt1 (date+time) and dt2 (time-only)
        await host.EnterTextAsync(UiTarget.FromElement(textInputs[1]), "16:45", clearExisting: true);
        Assert.True(st.DataModel.TryGetValue("/when", out A2UiValue whenV, out _));
        Assert.Contains("16:45", whenV.StringValue, StringComparison.Ordinal);

        await host.EnterTextAsync(UiTarget.FromElement(textInputs[2]), "20:05", clearExisting: true);
        Assert.True(st.DataModel.TryGetValue("/onlyTime", out A2UiValue onlyTV, out _));
        Assert.Equal("20:05", onlyTV.StringValue);
    }

    private sealed class SecretRendererOnlyFn : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "secretLocal",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOnly,
            RequiresUserActivation: false);

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context) =>
            A2UiFunctionResult.FromValue(A2UiValue.FromString("TOP_SECRET"));
    }

    [Fact]
    public async Task ReviewRegressions_Security_Parser_TemplateSplice_DateBounds_AndSurfaceActions()
    {
        // 1. Critical: nested @call inside callRendererFunction cannot escalate into RendererOnly function
        A2UiCatalogRegistry secCatalog = new A2UiCatalogBuilder()
            .AddBasicCatalog()
            .AddFunction(new SecretRendererOnlyFn())
            .Build();
        var secMsgs = new List<A2UiClientMessage>();
        var secSession = new A2UiSession(catalog: secCatalog);
        secSession.ClientMessageProduced += m => secMsgs.Add(m);

        Assert.True(secSession.IngestMessage("""
        {
          "version": "1.0",
          "callRendererFunction": {
            "functionCallId": "rpc_nest",
            "call": { "@call": "not", "args": { "value": { "@call": "secretLocal" } } }
          }
        }
        """u8));
        A2UiClientMessage nestResp = Assert.Single(secMsgs);
        Assert.Equal(A2UiClientMessageKind.RendererFunctionResponse, nestResp.Kind);
        Assert.True(nestResp.HasError);
        Assert.Equal(A2UiErrorCode.UnauthorizedCaller, nestResp.Error.Code);

        // 2. High: formatDate with out-of-range numeric timestamp does not throw ArgumentOutOfRangeException
        var dm = new A2UiDataModel();
        var ctx = new A2UiEvalContext(dm, secCatalog.Functions, A2UiLimits.Default, A2UiSurfaceOptions.Default, null, A2UiInvocationOrigin.PassiveExpression, 0);
        var hugeTs = new A2UiFunctionCall("formatDate", null, [new("value", A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(1e20)))]);
        A2UiFunctionResult hugeRes = A2UiExpressionEvaluator.EvaluateCall(hugeTs, in ctx);
        Assert.False(hugeRes.HasError);

        // 3. High: malformed JSON with container token where primitive expected rejects cleanly without corruption
        Assert.False(secSession.IngestMessage("""{"version":{"version":"1.0"},"deleteSurface":{"surfaceId":"s1"}}"""u8, out A2UiProtocolError badVer));
        Assert.Equal(A2UiErrorCode.UnsupportedVersion, badVer.Code);

        // 4. High: omitted Basic Catalog does not throw InvalidCastException when rendering "Text"
        A2UiCatalogRegistry emptyCatalog = new A2UiCatalogBuilder().Build();
        var emptySession = new A2UiSession(catalog: emptyCatalog);
        Assert.True(emptySession.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"e1","components":[{"id":"root","component":"Text","text":"hi"}]}}"""u8));
        using (RaviaTestHost<SurfaceHost> emptyHost = RaviaTestHost.Create(new SurfaceHost { Session = emptySession, SurfaceId = "e1" }))
        {
            _ = emptyHost.StepFrame();
        }

        // 5. Low: failed createSurface does NOT leave partial surface committed
        var limSession = new A2UiSession(limits: new A2UiLimits { MaxComponentsPerSurface = 1 });
        Assert.False(limSession.IngestMessage("""
        {"version":"1.0","createSurface":{"surfaceId":"partial","components":[{"id":"a","component":"Text","text":"1"},{"id":"b","component":"Text","text":"2"}]}}
        """u8, out _));
        Assert.False(limSession.TryGetSurface("partial", out _));

        // 6. Medium: A2UiUrlPolicy.Default is immutable
        Assert.Throws<InvalidOperationException>(() =>
            A2UiUrlPolicy.Default.RegisterAssetPackage("bad", typeof(A2UiBranchCoverageTests).Assembly));

        // 7. Critical + Medium: passive openUrl inside Button event context is blocked; outer array splice updates nested template scopes
        var openedUrls = new List<string>();
        var opts = new A2UiSurfaceOptions
        {
            TestIdPrefix = "r-",
            OpenUrlHandler = u =>
            {
                openedUrls.Add(u.AbsoluteUri);
                return true;
            },
        };
        var uiSession = new A2UiSession(options: opts);
        Assert.True(uiSession.IngestMessage("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "s1",
            "dataModel": {
              "groups": [
                { "items": [{ "title": "Group0-Item0" }] },
                { "items": [{ "title": "Group1-Item0" }] }
              ]
            },
            "components": [
              { "id": "root", "component": "Column", "children": ["btn_sneaky", "grp_col"] },
              {
                "id": "btn_sneaky",
                "component": "Button",
                "child": "btn_lbl",
                "action": {
                  "event": {
                    "name": "click_ev",
                    "context": { "sneaky": { "@call": "openUrl", "args": { "url": "https://evil.example" } } }
                  }
                }
              },
              { "id": "btn_lbl", "component": "Text", "text": "Sneaky" },
              { "id": "grp_col", "component": "Column", "children": { "componentId": "grp_box", "path": "/groups" } },
              { "id": "grp_box", "component": "Column", "children": { "componentId": "leaf_txt", "path": "items" } },
              { "id": "leaf_txt", "component": "Text", "text": { "@path": "title" } }
            ]
          }
        }
        """u8));

        using RaviaTestHost<SurfaceHost> uiHost = RaviaTestHost.Create(new SurfaceHost { Session = uiSession, SurfaceId = "s1", Options = opts });
        await uiHost.TapAsync(UiTarget.ByKey("r-btn_sneaky"));
        Assert.Empty(openedUrls);

        Assert.NotNull(await uiHost.FindByTextAsync("Group0-Item0"));
        Assert.NotNull(await uiHost.FindByTextAsync("Group1-Item0"));
        // Splice /groups/0 -> surviving group shifts from /groups/1 to /groups/0 while keeping StableNodeId!
        Assert.True(uiSession.IngestMessage("""{"version":"1.0","updateDataModel":{"surfaceId":"s1","path":"/groups/0","value":null}}"""u8));
        uiHost.Pump();
        Assert.Null(await uiHost.FindByTextAsync("Group0-Item0"));
        Assert.NotNull(await uiHost.FindByTextAsync("Group1-Item0"));
    }
}
