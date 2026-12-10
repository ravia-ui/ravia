using Ravia.Compiler.Parsing;
using Ravia.LanguageServer.Projection;
using Xunit;

namespace Ravia.LanguageServer.Tests;

public sealed class VirtualCSharpProjectorTests
{
    [Fact]
    public void Projector_RoundTripsEveryMappedCSharpTokenExactly()
    {
        const string source = """
            @using System.Collections.Generic

            <Col Class="flex-1 p-4">
                @foreach (ChatMessage msg in _messages)
                {
                    @if (msg.IsUser)
                    {
                        <Box Class="@(_active ? "bg-accent" : "bg-surface")">
                            <Text>@msg.Body</Text>
                        </Box>
                    }
                    else
                    {
                        <Text>@msg.Id</Text>
                    }
                }
                @for (int i = 0; i < 3; i++)
                {
                    <Text>@i</Text>
                }
                @switch (_mode)
                {
                    case 0:
                        <Text>Zero</Text>
                        break;
                    default:
                        <Text>Other</Text>
                        break;
                }
                <Virtualize Items="@_messages" Context="row">
                    <Text>@row.Body</Text>
                </Virtualize>
                <TextInput Value="@_draft" OnInput="@HandleMessageInput" OnSubmit="HandleSubmit(e)" />
                <CounterCard Title="@_draft" Subtitle="Fixed" />
            </Col>

            @code {
                private int _mode;
            }
            """;

        RazorDocumentModel parsed = RazorParser.Parse("/tmp/Sample/App.ravia", source, "Sample", "/tmp/Sample");
        ProjectedDocument projected = VirtualCSharpProjector.Project(parsed, source);

        Assert.Contains("__RaviaBind(HandleMessageInput);", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("HandleSubmit(in e);", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("foreach (var row in _messages)", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("typeof(CounterCard)", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("private int _mode;", projected.ProjectedCode, StringComparison.Ordinal);

        string[] tokensToVerify =
        {
            "ChatMessage",
            "_messages",
            "msg.IsUser",
            "msg.Body",
            "HandleMessageInput",
            "HandleSubmit",
            "CounterCard",
            "_mode",
        };

        foreach (string tok in tokensToVerify)
        {
            int raviaIdx = source.IndexOf(tok, StringComparison.Ordinal);
            Assert.True(raviaIdx >= 0, $"Token '{tok}' not found in test source.");
            Assert.True(
                projected.SpanMap.TryMapRaviaToProjected(raviaIdx, out int projIdx),
                $"Expected Ravia offset for '{tok}' to map to projected C#.");
            Assert.Equal(tok, projected.ProjectedCode.Substring(projIdx, tok.Length));

            Assert.True(
                projected.SpanMap.TryMapProjectedToRavia(projIdx, out int backIdx),
                $"Expected projected offset for '{tok}' to map back to Ravia.");
            Assert.Equal(raviaIdx, backIdx);

            Assert.True(
                projected.SpanMap.TryMapProjectedSpanToRavia(projIdx, tok.Length, out int spanStart, out int spanLen));
            Assert.Equal(raviaIdx, spanStart);
            Assert.Equal(tok.Length, spanLen);
        }

        // Unmapped offsets return false cleanly.
        Assert.False(projected.SpanMap.TryMapRaviaToProjected(999999, out _));
        Assert.False(projected.SpanMap.TryMapProjectedToRavia(999999, out _));
        Assert.False(projected.SpanMap.TryMapProjectedSpanToRavia(999999, 5, out _, out _));
    }

    [Fact]
    public void Projector_InjectsScopedCursorProbeInsideLoopScope()
    {
        const string source = """
            <Col>
                @foreach (ChatMessage msg in _messages)
                {
                    <Text>@msg.</Text>
                }
            </Col>
            """;

        int caret = source.IndexOf("@msg.", StringComparison.Ordinal) + "@msg.".Length;
        RazorDocumentModel parsed = RazorParser.Parse("/tmp/Sample/App.ravia", source, "Sample", "/tmp/Sample");
        ProjectedDocument projected = VirtualCSharpProjector.Project(parsed, source, caret, "msg.__ravia_cursor");

        Assert.True(projected.CursorProbeProjectedOffset > 0);
        Assert.Contains("msg.__ravia_cursor", projected.ProjectedCode, StringComparison.Ordinal);

        // Probe must appear inside the `foreach` block (between `{` and `}`).
        int foreachIdx = projected.ProjectedCode.IndexOf("foreach (ChatMessage msg in _messages)", StringComparison.Ordinal);
        int probeIdx = projected.ProjectedCode.IndexOf("msg.__ravia_cursor", StringComparison.Ordinal);
        Assert.True(probeIdx > foreachIdx);
    }

    [Fact]
    public void IncompleteCursorScanner_DetectsAllIncompleteTypingContexts()
    {
        // 1. Unclosed Tailwind Class attribute.
        string s1 = "<Box Class=\"flex-1 flex-col-";
        CursorContext c1 = IncompleteCursorScanner.Detect(s1, s1.Length);
        Assert.Equal(CursorContextKind.TailwindClass, c1.Kind);
        Assert.Equal("flex-col-", c1.Prefix);
        Assert.Equal("Box", c1.TargetTagName);

        // 2. Incomplete tag name.
        string s2 = "<Col><Scr";
        CursorContext c2 = IncompleteCursorScanner.Detect(s2, s2.Length);
        Assert.Equal(CursorContextKind.TagName, c2.Kind);
        Assert.Equal("Scr", c2.Prefix);

        // 3. Attribute name inside open tag.
        string s3 = "<TextInput Pl";
        CursorContext c3 = IncompleteCursorScanner.Detect(s3, s3.Length);
        Assert.Equal(CursorContextKind.AttributeName, c3.Kind);
        Assert.Equal("Pl", c3.Prefix);
        Assert.Equal("TextInput", c3.TargetTagName);

        // 4. Empty attribute position after space.
        string s4 = "<Button ";
        CursorContext c4 = IncompleteCursorScanner.Detect(s4, s4.Length);
        Assert.Equal(CursorContextKind.AttributeName, c4.Kind);
        Assert.Equal(string.Empty, c4.Prefix);

        // 5. Incomplete C# member access in text (`@msg.` and `@msg.Bo`).
        string s5 = "<Text>@msg.</Text>";
        CursorContext c5 = IncompleteCursorScanner.Detect(s5, s5.IndexOf("@msg.", StringComparison.Ordinal) + 5);
        Assert.Equal(CursorContextKind.CSharpMemberAccess, c5.Kind);
        Assert.Equal("msg", c5.ReceiverExpression);
        Assert.Equal(string.Empty, c5.Prefix);

        string s6 = "<Text>@msg.Bo";
        CursorContext c6 = IncompleteCursorScanner.Detect(s6, s6.Length);
        Assert.Equal(CursorContextKind.CSharpMemberAccess, c6.Kind);
        Assert.Equal("msg", c6.ReceiverExpression);
        Assert.Equal("Bo", c6.Prefix);

        // 6. Incomplete C# event handler attribute (`OnInput="@Ha`).
        string s7 = "<TextInput OnInput=\"@Ha";
        CursorContext c7 = IncompleteCursorScanner.Detect(s7, s7.Length);
        Assert.Equal(CursorContextKind.CSharpExpression, c7.Kind);
        Assert.Equal("Ha", c7.Prefix);

        // 7. Member access inside C# attribute (`@key="msg.I`).
        string s8 = "<Row @key=\"msg.I";
        CursorContext c8 = IncompleteCursorScanner.Detect(s8, s8.Length);
        Assert.Equal(CursorContextKind.CSharpMemberAccess, c8.Kind);
        Assert.Equal("msg", c8.ReceiverExpression);
        Assert.Equal("I", c8.Prefix);

        // 8. Implicit `@` expression in body.
        string s9 = "<Text>@_dra";
        CursorContext c9 = IncompleteCursorScanner.Detect(s9, s9.Length);
        Assert.Equal(CursorContextKind.CSharpExpression, c9.Kind);
        Assert.Equal("_dra", c9.Prefix);

        // 9. Indexer and method-call receiver member access (`@_items[0].` and `@GetItem().`).
        string s10 = "<Text>@_items[0].</Text>";
        CursorContext c10 = IncompleteCursorScanner.Detect(s10, s10.IndexOf("@_items[0].", StringComparison.Ordinal) + "@_items[0].".Length);
        Assert.Equal(CursorContextKind.CSharpMemberAccess, c10.Kind);
        Assert.Equal("_items[0]", c10.ReceiverExpression);
        Assert.Equal(string.Empty, c10.Prefix);

        string s11 = "<Text>@_items[0].Bo</Text>";
        CursorContext c11 = IncompleteCursorScanner.Detect(s11, s11.IndexOf("Bo", StringComparison.Ordinal) + 2);
        Assert.Equal(CursorContextKind.CSharpMemberAccess, c11.Kind);
        Assert.Equal("_items[0]", c11.ReceiverExpression);
        Assert.Equal("Bo", c11.Prefix);

        string s12 = "<Text>@GetItem().Na</Text>";
        CursorContext c12 = IncompleteCursorScanner.Detect(s12, s12.IndexOf("Na", StringComparison.Ordinal) + 2);
        Assert.Equal(CursorContextKind.CSharpMemberAccess, c12.Kind);
        Assert.Equal("GetItem()", c12.ReceiverExpression);
        Assert.Equal("Na", c12.Prefix);

        // 10. C# generic syntax (`Dictionary<string, int>`) and unexpected tag punctuation never hang or misclassify as markup.
        string genericSrc = "@code { private Dictionary<string, int> _map = new(); }";
        int afterComma = genericSrc.IndexOf(", ", StringComparison.Ordinal) + 2;
        CursorContext cGen1 = IncompleteCursorScanner.Detect(genericSrc, afterComma);
        Assert.Equal(CursorContextKind.None, cGen1.Kind);
        int insideGeneric = genericSrc.IndexOf("string", StringComparison.Ordinal) + 3;
        CursorContext cGen2 = IncompleteCursorScanner.Detect(genericSrc, insideGeneric);
        Assert.Equal(CursorContextKind.None, cGen2.Kind);

        string foreachGeneric = "@foreach (List<ChatMessage> grp in _groups) { }";
        int insideForeachGen = foreachGeneric.IndexOf("ChatMessage", StringComparison.Ordinal) + 4;
        Assert.Equal(CursorContextKind.None, IncompleteCursorScanner.Detect(foreachGeneric, insideForeachGen).Kind);

        // Markup immediately following text (`Line 1<Text`) or explicit expression (`@(expr)<Text`) MUST still be recognized!
        string afterText = "<Column>Line 1<Text Class=\"bg-ac";
        CursorContext cAfterText = IncompleteCursorScanner.Detect(afterText, afterText.Length);
        Assert.Equal(CursorContextKind.TailwindClass, cAfterText.Kind);
        Assert.Equal("bg-ac", cAfterText.Prefix);
        Assert.Equal("Text", cAfterText.TargetTagName);

        string afterExpr = "<Column>@(count + 1)<Text Class=\"bg-ac";
        CursorContext cAfterExpr = IncompleteCursorScanner.Detect(afterExpr, afterExpr.Length);
        Assert.Equal(CursorContextKind.TailwindClass, cAfterExpr.Kind);
        Assert.Equal("bg-ac", cAfterExpr.Prefix);
        Assert.Equal("Text", cAfterExpr.TargetTagName);

        // Braces inside C# strings (regular, verbatim, raw, interpolated with nested strings), char literals, and comments inside `@code` do not leak into markup!
        string codeWithBraces = "@code {\n    private string a = \"{\";\n    private string b = @\"{\";\n    private string c = \"\"\"{\"\"\";\n    private string interp = $\"{Get(\"{\")}\";\n    private string verbatimInterp = $@\"{a ?? \"{\"}\";\n    private string rawInterp = $$\"\"\"{{\"{\"}}\"\"\";\n    private char d = '{';\n    // {\n    /* { */\n}\n<Column>Line 1<Text Class=\"bg-ac";
        CursorContext cAfterCodeBraces = IncompleteCursorScanner.Detect(codeWithBraces, codeWithBraces.Length);
        Assert.Equal(CursorContextKind.TailwindClass, cAfterCodeBraces.Kind);
        Assert.Equal("bg-ac", cAfterCodeBraces.Prefix);
        Assert.Equal("Text", cAfterCodeBraces.TargetTagName);

        string badPunct = "<Box Class=\"p-2\" ,-! ";
        CursorContext cBad = IncompleteCursorScanner.Detect(badPunct, badPunct.Length);
        Assert.Equal(CursorContextKind.None, cBad.Kind);

        // 11. Mid-token Tailwind caret (`flex-|col-reverse`) replaces the entire token, not just the prefix before caret.
        string midTw = "<Col Class=\"flex-1 flex-col-reverse\">";
        int midCaret = midTw.IndexOf("flex-col-reverse", StringComparison.Ordinal) + "flex-".Length;
        CursorContext cMid = IncompleteCursorScanner.Detect(midTw, midCaret);
        Assert.Equal(CursorContextKind.TailwindClass, cMid.Kind);
        Assert.Equal("flex-", cMid.Prefix);
        Assert.Equal(midTw.IndexOf("flex-col-reverse", StringComparison.Ordinal), cMid.ReplaceStart);
        Assert.Equal("flex-col-reverse".Length, cMid.ReplaceLength);

        // 12. Empty input returns None.
        Assert.Equal(CursorContextKind.None, IncompleteCursorScanner.Detect(string.Empty, 0).Kind);
    }

    [Fact]
    public void Projector_ProjectsVideoAndNativeHostTypedBindingsAndMediaEvents()
    {
        const string source = """
            @using Ravia

            <Col Class="w-full h-full">
                <VideoSurface Source="@_url"
                       Controller="@_ctrl"
                       Playing="@_playing"
                       DrmProtected="@_drm"
                       OnStateChanged="@HandleState(e)"
                       OnTimeUpdated="@HandleTime(e)"
                       OnEnded="@HandleEnded"
                       OnError="@HandleError(e)"
                       Class="w-full aspect-video" />
                <NativeHost Host="@_surface" Class="w-full aspect-square" />
            </Col>

            @code {
                private string _url = "synthetic://nv12";
                private IVideoController? _ctrl;
                private INativeHostSurface? _surface;
                private bool _playing;
                private bool _drm;
                private void HandleState(in UiEvent e) { }
                private void HandleTime(in UiEvent e) { }
                private void HandleEnded() { }
                private void HandleError(in UiEvent e) { }
            }
            """;

        RazorDocumentModel parsed = RazorParser.Parse("/tmp/Sample/VideoApp.ravia", source, "Sample", "/tmp/Sample");
        ProjectedDocument projected = VirtualCSharpProjector.Project(parsed, source);

        Assert.Contains("global::Ravia.IVideoController?", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.INativeHostSurface?", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("HandleState(in e);", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("HandleTime(in e);", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("__RaviaBind(HandleEnded);", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("HandleError(in e);", projected.ProjectedCode, StringComparison.Ordinal);
    }

    [Fact]
    public void Projector_ProjectsScrollViewControllerAndScrollbarVisibilityTypedBindings()
    {
        const string source = """
            @using Ravia

            <ScrollView Controller="@_scroll" ScrollbarVisibility="@_vis" Class="w-full h-full">
                <Image Src="@_img" Gapless="@_gapless" Class="w-10 h-10" />
            </ScrollView>

            @code {
                private readonly RaviaScrollController _scroll = new();
                private ScrollbarVisibility _vis = ScrollbarVisibility.Auto;
                private ImageSource _img = ImageSource.None;
                private bool _gapless = true;
            }
            """;

        RazorDocumentModel parsed = RazorParser.Parse("/tmp/Sample/ScrollApp.ravia", source, "Sample", "/tmp/Sample");
        ProjectedDocument projected = VirtualCSharpProjector.Project(parsed, source);

        Assert.Contains("global::Ravia.RaviaScrollController?", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.ScrollbarVisibility __sbv", projected.ProjectedCode, StringComparison.Ordinal);
        Assert.Contains("bool __gapless", projected.ProjectedCode, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Projector_And_Handlers_SupportCustomComponentClass_NamedFragments_And_TypedContextCompletion()
    {
        const string csHelper = """
            using Ravia;

            namespace Sample;

            public readonly struct SampleVideoCtx
            {
                public bool Playing { get; init; }
                public float Progress { get; init; }
                public UiCommand TogglePlay { get; init; }
            }

            public sealed class SampleVideo : RaviaComponent
            {
                [Parameter] public string? Source { get; set; }
                [Parameter] public StyleOverride Style { get; set; }
                [Parameter] public RenderFragment<SampleVideoCtx> Controls { get; set; }
                [Parameter] public System.Action<VideoPlaybackState>? OnStateChanged { get; set; }
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }
            """;

        const string peerPanel = """
            @namespace Sample
            @using Ravia
            <SampleVideo Source="peer.mp4" Class="w-full">
                <Controls Context="c">
                    <Text>@(c.Playing ? "On" : "Off")</Text>
                </Controls>
            </SampleVideo>
            @code {
                [Parameter] public StyleOverride Style { get; set; }
                [Parameter] public RenderFragment ChildContent { get; set; }
            }
            """;

        const string source = """
            @namespace Sample
            @using Ravia
            <Col Class="w-full h-full">
                <SampleVideo Source="demo.mp4" Class="flex-1 w-full" OnStateChanged="@HandleState">
                    <Controls Context="v">
                        <Button OnClick="@v.TogglePlay">@(v.Playing ? "Pause" : "Play")</Button>
                    </Controls>
                </SampleVideo>
                <PeerPanel Class="w-full">
                    <Text>Inside peer</Text>
                </PeerPanel>
            </Col>
            @code {
                private void HandleState(VideoPlaybackState s) { _ = s; }
            }
            """;

        using var workspace = new Ravia.LanguageServer.Workspace.DirectCompilationWorkspace(
            inMemoryCsFiles: new Dictionary<string, string> { ["/tmp/Sample/SampleVideo.cs"] = csHelper },
            inMemoryPeerRaviaFiles: new Dictionary<string, string> { ["/tmp/Sample/PeerPanel.ravia"] = peerPanel });
        var store = new Ravia.LanguageServer.Workspace.DocumentStore();
        Ravia.LanguageServer.Workspace.OpenDocument doc = store.Upsert("file:///tmp/Sample/App.ravia", 1, source);

        // 1. Diagnostics: zero false RAV024/RAV026 or Roslyn errors.
        List<Ravia.LanguageServer.Protocol.LspDiagnostic> diags =
            await Ravia.LanguageServer.Handlers.DiagnosticsHandler.CollectAllDiagnosticsAsync(doc, workspace, CancellationToken.None);
        Assert.Empty(diags);

        // 2. Member completion on `v.` inside <Controls Context="v"> infers SampleVideoCtx!
        string completionSource = source.Replace("@(v.Playing ? \"Pause\" : \"Play\")", "@v.", StringComparison.Ordinal);
        Ravia.LanguageServer.Workspace.OpenDocument compDoc = store.Upsert("file:///tmp/Sample/App.ravia", 2, completionSource);
        int dotIdx = completionSource.IndexOf("@v.", StringComparison.Ordinal) + "@v.".Length;
        Ravia.LanguageServer.Protocol.LspCompletionList members =
            await Ravia.LanguageServer.Handlers.CompletionHandler.HandleAsync(
                compDoc,
                compDoc.Positions.GetPosition(dotIdx),
                workspace,
                CancellationToken.None);
        Assert.Contains(members.Items, i => i.Label == "TogglePlay");
        Assert.Contains(members.Items, i => i.Label == "Playing");
        Assert.Contains(members.Items, i => i.Label == "Progress");

        // 3. Attribute completion on <SampleVideo ...> offers `Class` because SampleVideo declares StyleOverride Style.
        const string attrSource = """
            @namespace Sample
            <SampleVideo Cl />
            """;
        Ravia.LanguageServer.Workspace.OpenDocument attrDoc = store.Upsert("file:///tmp/Sample/Attr.ravia", 1, attrSource);
        int attrOffset = attrSource.IndexOf("Cl", StringComparison.Ordinal) + 2;
        Ravia.LanguageServer.Protocol.LspCompletionList attrs =
            await Ravia.LanguageServer.Handlers.CompletionHandler.HandleAsync(
                attrDoc,
                attrDoc.Positions.GetPosition(attrOffset),
                workspace,
                CancellationToken.None);
        Assert.Contains(attrs.Items, i => i.Label == "Class");
    }
}
