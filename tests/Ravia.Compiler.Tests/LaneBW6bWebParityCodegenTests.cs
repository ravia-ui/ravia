using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class LaneBW6bWebParityCodegenTests
{
    private const string MinimalM7dWebStubCs = """
        namespace Ravia.Web
        {
            public interface IRaviaWebRenderable
            {
                void RenderWeb(scoped ref WebTreeBuilder b, global::Ravia.ComponentId selfId);
            }

            public delegate void WebRenderFragmentDelegate(object owner, scoped ref WebTreeBuilder b, global::Ravia.ComponentId ownerId, uint scopeKey);
            public delegate void WebRenderFragmentDelegate<TContext>(object owner, scoped ref WebTreeBuilder b, global::Ravia.ComponentId ownerId, uint scopeKey, in TContext context);

            public enum WebNodeKind : byte
            {
                Root = 0, Row = 1, Col = 2, Box = 3, Text = 4, Button = 5, TextInput = 6, TextArea = 7,
                ScrollView = 8, Popover = 9, Tooltip = 10, Image = 11, Icon = 12, Video = 13, MapView = 14,
                Canvas = 15, RichText = 16, GpuViewport = 17, NativeHost = 18,
            }

            [System.Runtime.CompilerServices.InterpolatedStringHandler]
            public ref struct WebInterpolatedStringHandler
            {
                public WebInterpolatedStringHandler(int literalLength, int formattedCount, WebTreeBuilder builder) { }
                public void AppendLiteral(string value) { }
                public void AppendFormatted<T>(T value, string? format = null) { }
                public void AppendFormatted(System.ReadOnlySpan<byte> value) { }
            }

            public ref struct WebTreeBuilder
            {
                public int OpenElement(WebNodeKind kind, uint compId, uint key, System.ReadOnlySpan<byte> cls, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) => 0;
                public int OpenElement(WebNodeKind kind, uint compId, uint key, [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cls, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) => 0;
                public int OpenElement(WebNodeKind kind, uint compId, uint key, string? cls, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) => 0;
                public void CloseElement() { }
                public void Text(uint compId, uint key, System.ReadOnlySpan<byte> cls, System.ReadOnlySpan<byte> text, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) { }
                public void Text(uint compId, uint key, System.ReadOnlySpan<byte> cls, [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) { }
                public void TextSpan(uint compId, uint key, System.ReadOnlySpan<byte> text) { }
                public void TextSpan(uint compId, uint key, [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text) { }
                public void TextInput(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? val, string? ph, bool multi, bool pwd, bool ro, ushort slot, global::Ravia.InteractionFlags flags, string? aria = null, string? testId = null) { }
                public void Icon(uint compId, uint key, System.ReadOnlySpan<byte> cls, global::Ravia.RaviaIcon icon) { }
                public void Image(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? src, string? alt = null, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = default) { }
                public void Image(uint compId, uint key, System.ReadOnlySpan<byte> cls, global::Ravia.ImageSource src, string? alt = null, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = default) { }
                public void OpenOverlay(WebNodeKind kind, uint compId, uint key, System.ReadOnlySpan<byte> cls, global::Ravia.OverlayPlacement placement, short offset, bool isOpen, bool isTooltip, ushort eventSlotId = 0) { }
                public void CloseOverlay() { }
                public void BindKeyedEvent<TArg>(global::Ravia.ComponentId ownerId, uint key, ushort slot, global::Ravia.UiEventKind kind, TArg arg, global::Ravia.KeyedEventThunk<TArg> thunk) { }
                public void BindContextCommand(global::Ravia.ComponentId ownerId, uint key, ushort slot, global::Ravia.UiEventKind kind, global::Ravia.UiCommand command) { }
            }
        }
        """;

    private const string FullParityWebStubCs = """
        namespace Ravia.Web
        {
            public interface IRaviaWebRenderable
            {
                void RenderWeb(scoped ref WebTreeBuilder b, global::Ravia.ComponentId selfId);
            }

            public delegate void WebRenderFragmentDelegate(object owner, scoped ref WebTreeBuilder b, global::Ravia.ComponentId ownerId, uint scopeKey);
            public delegate void WebRenderFragmentDelegate<TContext>(object owner, scoped ref WebTreeBuilder b, global::Ravia.ComponentId ownerId, uint scopeKey, in TContext context);

            public enum WebNodeKind : byte
            {
                Root = 0, Row = 1, Col = 2, Box = 3, Text = 4, Button = 5, TextInput = 6, TextArea = 7,
                ScrollView = 8, Popover = 9, Tooltip = 10, Image = 11, Icon = 12, Video = 13, MapView = 14,
                Canvas = 15, RichText = 16, GpuViewport = 17, NativeHost = 18, TextSpan = 19,
                Dialog = 20, BottomSheet = 21, LineBreak = 22,
            }

            [System.Flags]
            public enum WebEventMask : ushort
            {
                None = 0, Click = 1 << 0, PointerDown = 1 << 1, PointerMove = 1 << 2,
                PointerUp = 1 << 3, PointerCancel = 1 << 4, Focus = 1 << 5, Blur = 1 << 6,
                KeyDown = 1 << 7, KeyUp = 1 << 8, Wheel = 1 << 9, ContextMenu = 1 << 10,
                Close = 1 << 11, Draggable = 1 << 12, DropTarget = 1 << 13, ScrollSync = 1 << 14,
            }

            [System.Runtime.CompilerServices.InterpolatedStringHandler]
            public ref struct WebInterpolatedStringHandler
            {
                public WebInterpolatedStringHandler(int literalLength, int formattedCount, WebTreeBuilder builder) { }
                public void AppendLiteral(string value) { }
                public void AppendFormatted<T>(T value, string? format = null) { }
                public void AppendFormatted(System.ReadOnlySpan<byte> value) { }
            }

            public sealed class WebNodeTree
            {
                public int NodeCount => 0;
            }

            public ref struct WebTreeBuilder
            {
                public WebNodeTree Tree => null!;
                public int OpenElement(WebNodeKind kind, uint compId, uint key, System.ReadOnlySpan<byte> cls, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) => 0;
                public int OpenElement(WebNodeKind kind, uint compId, uint key, [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler cls, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) => 0;
                public int OpenElement(WebNodeKind kind, uint compId, uint key, string? cls, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) => 0;
                public void CloseElement() { }
                public void Text(uint compId, uint key, System.ReadOnlySpan<byte> cls, System.ReadOnlySpan<byte> text, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) { }
                public void Text(uint compId, uint key, System.ReadOnlySpan<byte> cls, [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text, ushort slot = 0, global::Ravia.InteractionFlags flags = default, string? aria = null, string? testId = null) { }
                public void TextSpan(uint compId, uint key, System.ReadOnlySpan<byte> text) { }
                public void TextSpan(uint compId, uint key, [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text) { }
                public void TextInput(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? val, string? ph, bool multi, bool pwd, bool ro, ushort slot, global::Ravia.InteractionFlags flags, string? aria = null, string? testId = null) { }
                public void Icon(uint compId, uint key, System.ReadOnlySpan<byte> cls, global::Ravia.RaviaIcon icon) { }
                public void Image(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? src, string? alt = null, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = default) { }
                public void Image(uint compId, uint key, System.ReadOnlySpan<byte> cls, global::Ravia.ImageSource src, string? alt = null, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = default) { }
                public void OpenOverlay(WebNodeKind kind, uint compId, uint key, System.ReadOnlySpan<byte> cls, global::Ravia.OverlayPlacement placement, short offset, bool isOpen, bool isTooltip, ushort eventSlotId = 0) { }
                public int OpenOverlay(WebNodeKind kind, uint compId, uint key, System.ReadOnlySpan<byte> cls, global::Ravia.OverlayPlacement placement, short offset, bool isOpen, bool isTooltip, ushort eventSlotId, bool closeOnOutsideClick, bool trapFocus, string? ariaLabel = null, string? testId = null) => 0;
                public void CloseOverlay() { }
                public int OpenRichText(uint compId, uint key, System.ReadOnlySpan<byte> cls, bool selectable = true, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = default, string? ariaLabel = null, string? testId = null) => 0;
                public void CloseRichText() { }
                public int RichTextSpan(uint compId, uint key, System.ReadOnlySpan<byte> cls, System.ReadOnlySpan<byte> text, ushort eventSlotId = 0, bool isInteractiveLink = false) => 0;
                public int RichTextSpan(uint compId, uint key, System.ReadOnlySpan<byte> cls, [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")] scoped WebInterpolatedStringHandler text, ushort eventSlotId = 0, bool isInteractiveLink = false) => 0;
                public void LineBreak(uint compId, uint key) { }
                public int OpenSelectionArea(uint compId, uint key, System.ReadOnlySpan<byte> cls, bool isOptOut = false, ushort eventSlotId = 0, string? ariaLabel = null, string? testId = null) => 0;
                public void CloseSelectionArea() { }
                public int OpenScrollView(uint compId, uint key, System.ReadOnlySpan<byte> cls, global::Ravia.ScrollDirection direction = global::Ravia.ScrollDirection.Vertical, ushort eventSlotId = 0, int scrollToEndKey = 0, bool anchorBottom = false, global::Ravia.RaviaScrollController? controller = null, string? ariaLabel = null, string? testId = null, float gapRow = 0f, float gapColumn = 0f, float initialViewportWidth = 0f, float initialViewportHeight = 0f, bool hasEndReachedHandler = false, float endReachedThreshold = 120f) => 0;
                public void CloseScrollView() { }
                public global::Ravia.VirtualizeWindow BeginVirtualize(uint compId, uint stableKey, int itemCount, float estimatedItemSize = 40f, int overscan = 3, int resetKey = 0, global::Ravia.Orientation orientation = global::Ravia.Orientation.Vertical, int ensureVisibleIndex = -1, float ensureVisibleMargin = 0f, int ensureVisibleKey = 0) => default;
                public void BeginVirtualizeItem(int slotIndex, int itemIndex, global::Ravia.Orientation orientation = global::Ravia.Orientation.Vertical) { }
                public void EndVirtualizeItem() { }
                public void EndVirtualize(in global::Ravia.VirtualizeWindow window) { }
                public int BeginDraggable<TPayload>(uint compId, uint stableKey, System.ReadOnlySpan<byte> cls, in TPayload payload, global::Ravia.DragTrigger trigger = global::Ravia.DragTrigger.PointerMove, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = default, string? ariaLabel = null, string? testId = null) => 0;
                public void EndDraggable() { }
                public int BeginDropTarget<TPayload>(uint compId, uint stableKey, System.ReadOnlySpan<byte> cls, bool hasCanAccept = false, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = default, string? ariaLabel = null, string? testId = null) => 0;
                public void EndDropTarget() { }
                public void SetNodeEventMask(int nodeIndex, WebEventMask mask) { }
                public void BindKeyedEvent<TArg>(global::Ravia.ComponentId ownerId, uint key, ushort slot, global::Ravia.UiEventKind kind, TArg arg, global::Ravia.KeyedEventThunk<TArg> thunk) { }
                public void BindContextCommand(global::Ravia.ComponentId ownerId, uint key, ushort slot, global::Ravia.UiEventKind kind, global::Ravia.UiCommand command) { }
            }
        }
        """;

    private sealed class InMemoryAdditionalText : AdditionalText
    {
        private readonly Microsoft.CodeAnalysis.Text.SourceText _text;

        public InMemoryAdditionalText(string path, string content)
        {
            Path = path;
            _text = Microsoft.CodeAnalysis.Text.SourceText.From(content);
        }

        public override string Path { get; }

        public override Microsoft.CodeAnalysis.Text.SourceText GetText(CancellationToken cancellationToken = default) => _text;
    }

    private sealed class DictOptionsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly DictOptions _global;

        public DictOptionsProvider(Dictionary<string, string> values) => _global = new DictOptions(values);

        public override AnalyzerConfigOptions GlobalOptions => _global;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => DictOptions.Empty;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => DictOptions.Empty;

        private sealed class DictOptions : AnalyzerConfigOptions
        {
            public static readonly DictOptions Empty = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
            private readonly Dictionary<string, string> _values;

            public DictOptions(Dictionary<string, string> values) => _values = values;

            public override bool TryGetValue(string key, out string value) => _values.TryGetValue(key, out value!);
        }
    }

    private static (GeneratorDriverRunResult Result, Compilation OutputCompilation) RunGenerator(
        string fileName,
        string content,
        bool fullParityStub)
    {
        string stub = fullParityStub ? FullParityWebStubCs : MinimalM7dWebStubCs;
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation([CSharpSyntaxTree.ParseText(stub)]);
        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = "TestB6b",
        };

        var generator = new RaviaRazorGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create<AdditionalText>(new InMemoryAdditionalText(fileName, content)),
            optionsProvider: new DictOptionsProvider(opts));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        return (driver.GetRunResult(), output);
    }

    private const string FullParityMarkup = """
        <Col Class="p-4 gap-3" OnWheel="@OnWheel" OnContextMenu="@OnContextMenu" OnPointerMove="@OnMove" OnKeyUp="@OnKeyUp">
            <Box Class="relative">
                <Button OnClick="@Toggle">Open</Button>
                <Popover Open="@_open" CloseOnOutsideClick="true" OnClose="@Close" OnKeyDown="@OnKeyDown">
                    <Text OnContextMenu="@OnContextMenu">Canonical close</Text>
                </Popover>
                <Popover Open="@_open2" DismissOnOutsideClick="true" OnClose="@Close">
                    <Text>Alias dismiss</Text>
                </Popover>
            </Box>

            <Canvas OnPaint="@Paint" OnWheel="@OnWheel" OnPointerMove="@OnMove" Class="w-[100px] h-[60px]" />
            <TextInput @bind-Value="_boundNote" Class="p-1" />
            <TextInput Value="@_payload" OnContextMenu="@OnContextMenu" Class="p-1" />
            <Icon Name="Check" OnClick="@ClickLink" />
            <Image Src="img/demo.png" OnContextMenu="@OnContextMenu" />

            <SelectionArea Class="p-2">
                <RichText Class="text-sm" Selectable="false" OnContextMenu="@OnContextMenu">
                    Hello <Span Class="font-bold" OnClick="@ClickLink">docs</Span><br />
                    <Span Class="italic" OnClick="@(() => SelectLine(1))">Line 1<br />Line 2</Span><Span><br /></Span>
                    @if (_open)
                    {
                        <Span Class="italic">extra</Span>
                    }
                </RichText>
                <SelectionOptOut Class="text-xs">No select</SelectionOptOut>
            </SelectionArea>

            @for (int p = 0; p < 2; p++)
            {
                <Box Class="relative">
                    <Popover @key="p" Open="@_open" CloseOnOutsideClick="true" OnClose="@(() => SelectLine(p))">
                        <Text>Keyed Popover @p</Text>
                    </Popover>
                </Box>
            }

            <ScrollView Class="h-[240px] flex flex-col-reverse gap-2"
                        Direction="Vertical"
                        OnEndReached="@OnEnd"
                        EndReachedThreshold="80">
                <Virtualize Items="@_items" ItemSize="40" Overscan="2" Context="item">
                    <Row @key="item"><Text>Item @item</Text></Row>
                </Virtualize>
            </ScrollView>

            <Draggable Payload="@_payload" OnPointerDown="@OnDown" Class="px-2">
                <Text>Drag</Text>
            </Draggable>
            <DropTarget TPayload="string" CanAccept="CanAccept" OnDrop="HandleDrop" OnContextMenu="@OnContextMenu" Class="px-2">
                <Text>Drop</Text>
            </DropTarget>
        </Col>
        @code {
            private bool _open;
            private bool _open2;
            private readonly int[] _items = [1, 2, 3];
            private readonly string _payload = "ok";
            private string _boundNote = "";
            private void Toggle() => _open = !_open;
            private void Close() => _open = false;
            private void SelectLine(int idx) { _ = idx; }
            private void Paint(scoped ref CanvasDrawContext ctx) { _ = ctx; }
            private void ClickLink() { }
            private void OnWheel(in UiEvent e) { _ = e; }
            private void OnContextMenu(in UiEvent e) { _ = e; }
            private void OnMove(in UiEvent e) { _ = e; }
            private void OnDown(in UiEvent e) { _ = e; }
            private void OnKeyDown(in UiEvent e) { _ = e; }
            private void OnKeyUp(in UiEvent e) { _ = e; }
            private void OnEnd() { }
            private bool CanAccept(string p) => p.Length > 0;
            private void HandleDrop(string p) { _ = p; }
        }
        """;

    [Fact]
    public void Compiler_HasDomParityApi_EmitsFullWebParityCalls_WithZeroDiagnostics()
    {
        (GeneratorDriverRunResult res, Compilation comp) = RunGenerator("ParityPanel.ravia", FullParityMarkup, fullParityStub: true);

        Assert.Empty(res.Diagnostics);
        Assert.Empty(comp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        string src = res.GeneratedTrees.Single(static t => t.FilePath.Contains("ParityPanel", StringComparison.Ordinal)).ToString();
        int renderWebIdx = src.IndexOf("public void RenderWeb(", StringComparison.Ordinal);
        int dispatchIdx = src.IndexOf("public override void DispatchEvent(", StringComparison.Ordinal);
        Assert.True(renderWebIdx > 0 && dispatchIdx > renderWebIdx);
        string renderWeb = src.Substring(renderWebIdx, dispatchIdx - renderWebIdx);

        // Rich events mask emitted across Col, Canvas, Text, TextInput, Icon, Image, Popover, RichText, SelectionArea, Draggable, DropTarget.
        Assert.Contains("b.SetNodeEventMask(", renderWeb, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.Web.WebEventMask.Wheel", renderWeb, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.Web.WebEventMask.ContextMenu", renderWeb, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.Web.WebEventMask.PointerMove", renderWeb, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.Web.WebEventMask.PointerDown", renderWeb, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.Web.WebEventMask.KeyDown", renderWeb, StringComparison.Ordinal);
        Assert.Contains("global::Ravia.Web.WebEventMask.KeyUp", renderWeb, StringComparison.Ordinal);
        Assert.Contains("b.OpenElement(global::Ravia.Web.WebNodeKind.Canvas", renderWeb, StringComparison.Ordinal);
        Assert.True(renderWeb.Split("b.SetNodeEventMask(").Length - 1 >= 10, "Expected SetNodeEventMask on Col, Button, Popover, Text, Canvas, TextInput, Icon, Image, SelectionArea, RichText, Draggable, DropTarget.");
        Assert.Contains("global::Ravia.Web.WebEventMask.None", renderWeb, StringComparison.Ordinal);
        Assert.True(renderWeb.Split("b.BindKeyedEvent(").Length - 1 >= 3, "Expected keyed event bindings on both segments of multi-line <Span OnClick> and keyed <Popover OnClose>.");
        Assert.True(renderWeb.Split("b.LineBreak(").Length - 1 >= 3, "Expected b.LineBreak for standalone, inline <Span>Line 1<br/>Line 2</Span>, and <Span><br/></Span>.");

        // Canonical CloseOnOutsideClick AND DismissOnOutsideClick alias both emit closeOnOutsideClick: true.
        Assert.Contains("closeOnOutsideClick: true", renderWeb, StringComparison.Ordinal);

        // RichText + clickable Span + LineBreak + SelectionArea / SelectionOptOut.
        Assert.Contains("b.OpenRichText(", renderWeb, StringComparison.Ordinal);
        Assert.Contains("b.RichTextSpan(", renderWeb, StringComparison.Ordinal);
        Assert.Contains("ravia-richtext-link", renderWeb, StringComparison.Ordinal);
        Assert.Contains(", true);", renderWeb, StringComparison.Ordinal);
        Assert.Contains("b.LineBreak(", renderWeb, StringComparison.Ordinal);
        Assert.Contains("b.CloseRichText()", renderWeb, StringComparison.Ordinal);
        Assert.Contains("b.OpenSelectionArea(", renderWeb, StringComparison.Ordinal);
        Assert.Contains("select-text", renderWeb, StringComparison.Ordinal);
        Assert.Contains("select-none", renderWeb, StringComparison.Ordinal);

        // Windowed ScrollView + Virtualize with gapRow=8f (gap-2), anchorBottom=true (flex-col-reverse), initialViewportHeight=240f, OnEndReached.
        Assert.Contains("b.OpenScrollView(", renderWeb, StringComparison.Ordinal);
        Assert.Contains(", true, null, null, null, 8f, 8f, 0f, 240f, true, 80f);", renderWeb, StringComparison.Ordinal);
        Assert.Contains("b.BeginVirtualize(", renderWeb, StringComparison.Ordinal);
        Assert.Contains("b.BeginVirtualizeItem(", renderWeb, StringComparison.Ordinal);
        Assert.Contains("b.EndVirtualizeItem()", renderWeb, StringComparison.Ordinal);
        Assert.Contains("b.EndVirtualize(in __wvw", renderWeb, StringComparison.Ordinal);
        Assert.Contains("b.CloseScrollView()", renderWeb, StringComparison.Ordinal);

        // Typed Draggable & DropTarget with non-zero eventSlotId (RecordWebEventBinding fix).
        Assert.Contains("b.BeginDraggable(", renderWeb, StringComparison.Ordinal);
        Assert.Contains("b.BeginDropTarget<string>(", renderWeb, StringComparison.Ordinal);
        int dropIdx = renderWeb.IndexOf("b.BeginDropTarget<string>(", StringComparison.Ordinal);
        int dropLineEnd = renderWeb.IndexOf('\n', dropIdx);
        string dropCall = dropLineEnd > dropIdx ? renderWeb.Substring(dropIdx, dropLineEnd - dropIdx) : renderWeb.Substring(dropIdx);
        Assert.DoesNotContain(", true, 0,", dropCall, StringComparison.Ordinal);
        Assert.Contains(", true, ", dropCall, StringComparison.Ordinal);
    }

    [Fact]
    public void Compiler_MinimalM7dStub_FallsBackCleanly_WhenHasDomParityApiIsFalse()
    {
        (GeneratorDriverRunResult res, Compilation comp) = RunGenerator("ParityMinimal.ravia", FullParityMarkup, fullParityStub: false);

        Assert.Empty(res.Diagnostics);
        Assert.Empty(comp.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));

        string src = res.GeneratedTrees.Single(static t => t.FilePath.Contains("ParityMinimal", StringComparison.Ordinal)).ToString();
        int renderWebIdx = src.IndexOf("public void RenderWeb(", StringComparison.Ordinal);
        int dispatchIdx = src.IndexOf("public override void DispatchEvent(", StringComparison.Ordinal);
        Assert.True(renderWebIdx > 0 && dispatchIdx > renderWebIdx);
        string renderWeb = src.Substring(renderWebIdx, dispatchIdx - renderWebIdx);

        Assert.DoesNotContain("b.OpenScrollView(", renderWeb, StringComparison.Ordinal);
        Assert.DoesNotContain("b.BeginVirtualize(", renderWeb, StringComparison.Ordinal);
        Assert.DoesNotContain("b.BeginDraggable(", renderWeb, StringComparison.Ordinal);
        Assert.DoesNotContain("b.BeginDropTarget<", renderWeb, StringComparison.Ordinal);
        Assert.DoesNotContain("b.OpenRichText(", renderWeb, StringComparison.Ordinal);
        Assert.DoesNotContain("b.SetNodeEventMask(", renderWeb, StringComparison.Ordinal);
    }

    [Fact]
    public void Compiler_HasImageAriaApi_ProbesParameterCountAndNames_AndCapabilitiesEqualityDistinguishesFlag()
    {
        const string markup = """
            <Col>
                <Image Src="img/demo.png" Alt="Demo" AriaLabel="p:img" TestId="tid:img" />
                <SvgImage Src="img/badge.svg" Alt="Badge" AriaLabel="p:svg" TestId="tid:svg" />
            </Col>
            """;

        string stub9Param = FullParityWebStubCs.Replace(
            "public void Image(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? src, string? alt = null, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = default) { }",
            "public void Image(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? src, string? alt = null, ushort eventSlotId = 0, float focalX = 0.5f, float focalY = 0.5f, float zoom = 1f) { }");

        string stub10ParamMissingTestId = FullParityWebStubCs.Replace(
            "public void Image(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? src, string? alt = null, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = default) { }",
            "public void Image(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? src, string? alt = null, ushort eventSlotId = 0, float focalX = 0.5f, float focalY = 0.5f, float zoom = 1f, string? ariaLabel = null) { }");

        string stub11Param = FullParityWebStubCs.Replace(
            "public void Image(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? src, string? alt = null, ushort eventSlotId = 0, global::Ravia.InteractionFlags flags = default) { }",
            "public void Image(uint compId, uint key, System.ReadOnlySpan<byte> cls, string? src, string? alt = null, ushort eventSlotId = 0, float focalX = 0.5f, float focalY = 0.5f, float zoom = 1f, string? ariaLabel = null, string? testId = null) { }");

        (GeneratorDriverRunResult res9, Compilation comp9) = RunGeneratorWithStub("Img9.ravia", markup, stub9Param);
        Assert.Empty(res9.Diagnostics);
        Assert.Empty(comp9.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        string src9 = res9.GeneratedTrees.Single(static t => t.FilePath.Contains("Img9", StringComparison.Ordinal)).ToString();
        Assert.DoesNotContain("ariaLabel:", src9, StringComparison.Ordinal);
        Assert.DoesNotContain("testId:", src9, StringComparison.Ordinal);

        (GeneratorDriverRunResult res10, Compilation comp10) = RunGeneratorWithStub("Img10.ravia", markup, stub10ParamMissingTestId);
        Assert.Empty(res10.Diagnostics);
        Assert.Empty(comp10.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        string src10 = res10.GeneratedTrees.Single(static t => t.FilePath.Contains("Img10", StringComparison.Ordinal)).ToString();
        Assert.DoesNotContain("ariaLabel:", src10, StringComparison.Ordinal);
        Assert.DoesNotContain("testId:", src10, StringComparison.Ordinal);

        (GeneratorDriverRunResult res11, Compilation comp11) = RunGeneratorWithStub("Img11.ravia", markup, stub11Param);
        Assert.Empty(res11.Diagnostics);
        Assert.Empty(comp11.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        string src11 = res11.GeneratedTrees.Single(static t => t.FilePath.Contains("Img11", StringComparison.Ordinal)).ToString();
        Assert.Contains("ariaLabel: \"p:img\", testId: \"tid:img\"", src11, StringComparison.Ordinal);
        Assert.Contains("ariaLabel: \"p:svg\", testId: \"tid:svg\"", src11, StringComparison.Ordinal);

        // Verify incremental cache key equality distinguishes HasImageAriaApi.
        var capFalse = new Ravia.Compiler.Emission.WebEmissionCapabilities(true, true, true, true, true, true, true, true, hasImageAriaApi: false);
        var capTrue = new Ravia.Compiler.Emission.WebEmissionCapabilities(true, true, true, true, true, true, true, true, hasImageAriaApi: true);
        var capTrueCopy = new Ravia.Compiler.Emission.WebEmissionCapabilities(true, true, true, true, true, true, true, true, hasImageAriaApi: true);
        Assert.False(capFalse.Equals(capTrue));
        Assert.True(capTrue.Equals(capTrueCopy));
        Assert.Equal(capTrue.GetHashCode(), capTrueCopy.GetHashCode());
        Assert.NotEqual(capFalse.GetHashCode(), capTrue.GetHashCode());
    }

    private static (GeneratorDriverRunResult Result, Compilation OutputCompilation) RunGeneratorWithStub(
        string fileName,
        string content,
        string stubCs)
    {
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation([CSharpSyntaxTree.ParseText(stubCs)]);
        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["build_property.RootNamespace"] = "TestB6b",
        };

        var generator = new RaviaRazorGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create<AdditionalText>(new InMemoryAdditionalText(fileName, content)),
            optionsProvider: new DictOptionsProvider(opts));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        return (driver.GetRunResult(), output);
    }
}
