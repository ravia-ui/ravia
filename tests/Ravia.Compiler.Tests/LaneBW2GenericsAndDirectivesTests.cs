using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class LaneBW2GenericsAndDirectivesTests
{
    private const string SharedBaseCs = """
        using System;
        using System.Collections.Generic;
        using Ravia;

        namespace TestB2
        {
            public interface ILabelService
            {
                string Prefix { get; }
            }

            public sealed class DemoLabelService : ILabelService
            {
                public string Prefix => "SVC:";
            }

            public abstract class SelectableBase<T> : RaviaComponent
                where T : IEquatable<T>
            {
                [Inject]
                public ILabelService LabelSvc { get; set; } = null!;

                [CascadingParameter]
                public string? BannerTitle { get; set; }

                [Parameter]
                public T? Selected { get; set; }

                [Parameter]
                public RaviaCallback<T> SelectedChanged { get; set; }

                protected bool IsSame(T a, T b) => EqualityComparer<T>.Default.Equals(a, b);
            }

            public sealed class SealedBase : RaviaComponent
            {
                public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
            }

            public static class StaticBase { }

            public interface IBaseMarker { }

            public class PlainNonComponent { }
        }
        """;

    private static (GeneratorDriverRunResult Result, Compilation OutputCompilation) RunB2(
        (string FileName, string Content)[] files,
        string? extraCs = SharedBaseCs,
        string rootNamespace = "TestB2")
    {
        SyntaxTree[] trees = extraCs is not null
            ? [CSharpSyntaxTree.ParseText(extraCs)]
            : Array.Empty<SyntaxTree>();
        CSharpCompilation compilation = RazorParserTests.CreateBaseCompilation(trees);

        var texts = new AdditionalText[files.Length];
        for (int i = 0; i < files.Length; i++)
        {
            texts[i] = new RazorParserTests.InMemoryAdditionalText("/proj/" + files[i].FileName, files[i].Content);
        }

        var generator = new RaviaRazorGenerator();
        var options = new RazorParserTests.TestAnalyzerConfigOptionsProvider(rootNamespace, "/proj");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            additionalTexts: ImmutableArray.Create(texts),
            optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        return (driver.GetRunResult(), output);
    }

    private static Assembly EmitAssembly(Compilation compilation)
    {
        using var peStream = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult emit = compilation.Emit(peStream);
        if (!emit.Success)
        {
            string errs = string.Join(Environment.NewLine, emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
            Assert.Fail("Compilation failed:" + Environment.NewLine + errs);
        }

        peStream.Position = 0;
        var alc = new AssemblyLoadContext("LaneBW2_" + Guid.NewGuid().ToString("N"), isCollectible: true);
        return alc.LoadFromStream(peStream);
    }

    private sealed class SimpleServiceProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object> _map;

        public SimpleServiceProvider(params (Type ServiceType, object Instance)[] entries)
        {
            _map = new Dictionary<Type, object>(entries.Length);
            for (int i = 0; i < entries.Length; i++)
            {
                _map[entries[i].ServiceType] = entries[i].Instance;
            }
        }

        public object? GetService(Type serviceType) => _map.TryGetValue(serviceType, out object? v) ? v : null;
    }

    [Fact]
    public void GenericComponent_ExplicitAndInferredTypeArgs_ConstraintsAndHotReload()
    {
        const string pickerMarkup = """
            @namespace TestB2
            @using System
            @using Ravia
            @typeparam TItem where TItem : IEquatable<TItem>
            @inherits SelectableBase<TItem>

            <Col Class="gap-1">
                <Icon Path="M 0 0 L 10 10" Class="w-4 h-4" />
                <Image Src="https://example.com/pic.png" Class="w-4 h-4" />
                <Text>@LabelSvc.Prefix @BannerTitle</Text>
                @if (Items is not null)
                {
                    @for (int i = 0; i < Items.Length; i++)
                    {
                        <Row @key="i" Class="gap-1">
                            @if (ItemTemplate.HasValue)
                            {
                                @ItemTemplate(Items[i])
                            }
                            else
                            {
                                <Text>@(Items[i]?.ToString() ?? "")</Text>
                            }
                        </Row>
                    }
                }
            </Col>

            @code {
                [Parameter] public TItem[]? Items { get; set; }
                [Parameter] public RenderFragment<TItem> ItemTemplate { get; set; }
            }
            """;

        const string dataTagMarkup = """
            @namespace TestB2
            @using Ravia
            @typeparam T

            <Box Class="p-1">
                <Text>@(Value?.ToString() ?? "")</Text>
            </Box>

            @code {
                [Parameter] public T? Value { get; set; }
            }
            """;

        const string hostMarkup = """
            @namespace TestB2
            @using Ravia

            <CascadingValue Value="@_banner">
                <Col Class="gap-2">
                    <Picker TItem="int" Items="@_nums" Selected="@_selectedNum" SelectedChanged="OnNumPicked" />
                    <Picker Items="@_words" Selected="@_selectedWord" SelectedChanged="OnWordPicked">
                        <ItemTemplate Context="x">
                            <Text>WORD:@x</Text>
                        </ItemTemplate>
                    </Picker>
                    <DataTag Value="@GetTagValue()" />
                </Col>
            </CascadingValue>

            @code {
                private string _banner = "Hello";
                private int[] _nums = [10, 20];
                private int _selectedNum = 10;
                private string[] _words = ["alpha", "beta"];
                private string _selectedWord = "alpha";

                private void OnNumPicked(int n) => _selectedNum = n;
                private void OnWordPicked(string w) => _selectedWord = w;
                private static int GetTagValue() => 777;
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunB2([
            ("Picker.ravia", pickerMarkup),
            ("DataTag.ravia", dataTagMarkup),
            ("HostPage.ravia", hostMarkup),
        ]);

        Assert.Empty(result.Diagnostics);

        string pickerGen = result.GeneratedTrees.Single(t => t.FilePath.EndsWith("Picker.ravia.g.cs", StringComparison.Ordinal)).GetText().ToString();
        string dataTagGen = result.GeneratedTrees.Single(t => t.FilePath.EndsWith("DataTag.ravia.g.cs", StringComparison.Ordinal)).GetText().ToString();
        string hostGen = result.GeneratedTrees.Single(t => t.FilePath.EndsWith("HostPage.ravia.g.cs", StringComparison.Ordinal)).GetText().ToString();

        // ENC0021 Hot Reload guard: ZERO `static readonly` fields inside generic component generated sources.
        Assert.DoesNotContain("static readonly", pickerGen, StringComparison.Ordinal);
        Assert.DoesNotContain("static readonly", dataTagGen, StringComparison.Ordinal);

        // Inherited DI constructor generated for Picker<TItem> from SelectableBase<TItem>'s [Inject].
        Assert.Contains("public partial class Picker<TItem> : SelectableBase<TItem>", pickerGen, StringComparison.Ordinal);
        Assert.Contains("where TItem : IEquatable<TItem>", pickerGen, StringComparison.Ordinal);
        Assert.Contains("ILabelService", pickerGen, StringComparison.Ordinal);

        // Option 1B pure-data fallback helper emitted for DataTag Value="@GetTagValue()".
        Assert.Contains("__RenderGenericChild_", hostGen, StringComparison.Ordinal);

        // Emit and execute on ComponentHost + FrameArena!
        Assembly asm = EmitAssembly(output);
        Type labelSvcIface = asm.GetType("TestB2.ILabelService")!;
        object labelSvcInst = Activator.CreateInstance(asm.GetType("TestB2.DemoLabelService")!)!;
        var sp = new SimpleServiceProvider((labelSvcIface, labelSvcInst));

        var comp = (RaviaComponent)Activator.CreateInstance(asm.GetType("TestB2.HostPage")!)!;
        using var arena = new FrameArena();
        var host = new ComponentHost();
        host.ConfigureServices(sp);
        ComponentId rootId = host.MountRoot(comp);

        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
        b.AttachContext(default, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();

        var texts = new List<string>();
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text)
            {
                texts.Add(System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes.Slice((int)nodes[i].TextUtf8Offset, (int)nodes[i].TextUtf8Length)));
            }
        }

        Assert.Contains(texts, t => t.Contains("SVC:", StringComparison.Ordinal) && t.Contains("Hello", StringComparison.Ordinal));
        Assert.Contains("10", texts);
        Assert.Contains("20", texts);
        Assert.Contains("WORD:alpha", texts);
        Assert.Contains("WORD:beta", texts);
        Assert.Contains("777", texts);

        // --- Diagnostic rejections ---
        // 1. Duplicate @typeparam & allows ref struct -> RAV046
        (GeneratorDriverRunResult dupTp, _) = RunB2([("DupTp.ravia", """
            @namespace TestB2
            @typeparam T
            @typeparam T
            <Box />
            """)]);
        Assert.Contains(dupTp.Diagnostics, d => d.Id == "RAV046");

        (GeneratorDriverRunResult allowsRef, _) = RunB2([("AllowsRef.ravia", """
            @namespace TestB2
            @typeparam T where T : allows ref struct
            <Box />
            """)]);
        Assert.Contains(allowsRef.Diagnostics, d => d.Id == "RAV046");

        // 2. Duplicate / circular / sealed / static / interface / non-RaviaComponent @inherits -> RAV048
        (GeneratorDriverRunResult dupInh, _) = RunB2([("DupInh.ravia", """
            @namespace TestB2
            @inherits RaviaComponent
            @inherits RaviaComponent
            <Box />
            """)]);
        Assert.Contains(dupInh.Diagnostics, d => d.Id == "RAV048");

        (GeneratorDriverRunResult cycleInh, _) = RunB2([
            ("CycleA.ravia", """
                @namespace TestB2
                @inherits CycleB
                <Box />
                """),
            ("CycleB.ravia", """
                @namespace TestB2
                @inherits CycleA
                <Box />
                """),
        ]);
        Assert.Contains(cycleInh.Diagnostics, d => d.Id == "RAV048");

        foreach (string badBase in new[] { "SealedBase", "StaticBase", "IBaseMarker", "PlainNonComponent" })
        {
            (GeneratorDriverRunResult badBaseRes, _) = RunB2([("BadBase.ravia", $$"""
                @namespace TestB2
                @inherits {{badBase}}
                <Box />
                """)]);
            Assert.Contains(badBaseRes.Diagnostics, d => d.Id == "RAV048");
        }

        // 3. @inherits in _Imports.ravia -> RAV003
        (GeneratorDriverRunResult importsInh, _) = RunB2([
            ("_Imports.ravia", "@inherits RaviaComponent"),
            ("Simple.ravia", "<Box />"),
        ]);
        Assert.Contains(importsInh.Diagnostics, d => d.Id == "RAV003");

        // 4. Uninferrable generic with fragment/callback/@bind/@ref -> RAV047
        (GeneratorDriverRunResult uninfFrag, _) = RunB2([
            ("Picker.ravia", pickerMarkup),
            ("BadHost.ravia", """
                @namespace TestB2
                @using Ravia
                <Picker Items="@GetUnknown()">
                    <ItemTemplate Context="x"><Text>@x</Text></ItemTemplate>
                </Picker>
                @code {
                    private static string[] GetUnknown() => ["a"];
                }
                """),
        ]);
        Assert.Contains(uninfFrag.Diagnostics, d => d.Id == "RAV047");

        // 5. [RaviaPreview] on generic .ravia and generic .ravia.cs -> RAV030
        (GeneratorDriverRunResult prevRavia, _) = RunB2([("GenPrev.ravia", """
            @namespace TestB2
            @using Ravia
            @typeparam T
            @attribute [RaviaPreview]
            <Box />
            """)]);
        Assert.Contains(prevRavia.Diagnostics, d => d.Id == "RAV030");

        const string genPrevCs = SharedBaseCs + """
            namespace TestB2
            {
                [Ravia.RaviaPreview]
                public sealed class CsGenericPreview<T> : Ravia.RaviaComponent
                {
                    public override void Render(scoped ref Ravia.FrameBuilder b, Ravia.ComponentId selfId) { }
                }
            }
            """;
        (GeneratorDriverRunResult prevCs, _) = RunB2([("Anchor.ravia", "<Box />")], extraCs: genPrevCs);
        Assert.Contains(prevCs.Diagnostics, d => d.Id == "RAV030");
    }

    [Fact]
    public void RefCapture_ConditionalUnmountClearsAndRejectsPrimitives()
    {
        const string probeMarkup = """
            @namespace TestB2
            @using Ravia
            <Text>@Label</Text>
            @code {
                [Parameter] public string Label { get; set; } = "";
            }
            """;

        const string cardMarkup = """
            @namespace TestB2
            @using Ravia
            <Box Class="p-2">
                @if (ChildContent.HasValue)
                {
                    @ChildContent
                }
            </Box>
            @code {
                [Parameter] public RenderFragment ChildContent { get; set; }
            }
            """;

        const string hostMarkup = """
            @namespace TestB2
            @using Ravia

            <Col Class="gap-1">
                <ProbeChild @ref="_always" Label="Always" />
                @if (ShowPrimary)
                {
                    <ProbeChild @ref="_picker" Label="Primary" />
                }
                else if (ShowAlt)
                {
                    <ProbeChild @ref="_picker" Label="Alt" />
                }
                <CardWrap>
                    <ProbeChild @ref="_inFragment" Label="Frag" />
                </CardWrap>
                <Text>Tick:@Tick</Text>
            </Col>

            @code {
                public ProbeChild? _always;
                public ProbeChild? _picker;
                public ProbeChild? _inFragment;
                public bool ShowPrimary = true;
                public bool ShowAlt;
                public int Tick;

                public void BumpTick()
                {
                    Tick++;
                    StateHasChanged();
                }

                public void SetFlags(bool primary, bool alt)
                {
                    ShowPrimary = primary;
                    ShowAlt = alt;
                    StateHasChanged();
                }
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunB2([
            ("ProbeChild.ravia", probeMarkup),
            ("CardWrap.ravia", cardMarkup),
            ("RefHost.ravia", hostMarkup),
        ]);
        Assert.Empty(result.Diagnostics);

        Assembly asm = EmitAssembly(output);
        Type hostType = asm.GetType("TestB2.RefHost")!;
        Type probeType = asm.GetType("TestB2.ProbeChild")!;
        PropertyInfo labelProp = probeType.GetProperty("Label")!;
        FieldInfo alwaysField = hostType.GetField("_always")!;
        FieldInfo pickerField = hostType.GetField("_picker")!;
        FieldInfo fragField = hostType.GetField("_inFragment")!;

        var comp = (RaviaComponent)Activator.CreateInstance(hostType)!;
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(comp);

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        // Frame 1: Primary mounted, fragment mounted.
        RenderOnce();
        Assert.NotNull(alwaysField.GetValue(comp));
        object? picker1 = pickerField.GetValue(comp);
        Assert.NotNull(picker1);
        Assert.Equal("Primary", (string)labelProp.GetValue(picker1)!);
        object? frag1 = fragField.GetValue(comp);
        Assert.NotNull(frag1);

        // Frame 2: Parent re-renders while CardWrap is memoized -> _inFragment MUST remain preserved!
        hostType.GetMethod("BumpTick")!.Invoke(comp, null);
        RenderOnce();
        Assert.Same(frag1, fragField.GetValue(comp));
        Assert.Same(picker1, pickerField.GetValue(comp));

        // Frame 3: Flip to Alt branch (multi-branch deduplication -> _picker captures Alt without being cleared!).
        hostType.GetMethod("SetFlags")!.Invoke(comp, [false, true]);
        RenderOnce();
        object? pickerAlt = pickerField.GetValue(comp);
        Assert.NotNull(pickerAlt);
        Assert.Equal("Alt", (string)labelProp.GetValue(pickerAlt)!);

        // Frame 4: Both branches false -> _picker cleared to null on exact unmount frame!
        hostType.GetMethod("SetFlags")!.Invoke(comp, [false, false]);
        RenderOnce();
        Assert.Null(pickerField.GetValue(comp));
        Assert.Same(frag1, fragField.GetValue(comp));

        // Primitive @ref rejected with RAV049.
        (GeneratorDriverRunResult primRef, _) = RunB2([("PrimRef.ravia", """
            @namespace TestB2
            <Box @ref="_x" />
            @code { private object? _x; }
            """)]);
        Assert.Contains(primRef.Diagnostics, d => d.Id == "RAV049");
    }

    [Fact]
    public void BindAfterAndEvent_InputsAndCustomComponents()
    {
        const string customPickerMarkup = """
            @namespace TestB2
            @using Ravia
            <Text>@Selected</Text>
            @code {
                [Parameter] public int Selected { get; set; }
                [Parameter] public RaviaCallback<int> OnPicked { get; set; }
                [Parameter] public RaviaCallback<int> SelectedChanged { get; set; }

                public void FirePick(int v) => OnPicked.Invoke(v);
            }
            """;

        const string bindHostMarkup = """
            @namespace TestB2
            @using System.Collections.Generic
            @using Ravia

            <Col Class="gap-2">
                <TextInput @bind-Value="_text" @bind-Value:event="OnChange" @bind-Value:after="OnInputAfter" OnChange="OnExplicitChange" />
                <TextArea @bind-Value="_notes" @bind-Value:after="OnNotesAfter" OnInput="OnExplicitInput" />
                <CustomPicker @ref="_picker" @bind-Selected:after="OnPickerAfter" @bind-Selected:event="OnPicked" @bind-Selected="_selected" />
            </Col>

            @code {
                public CustomPicker? _picker;
                public string _text = "init";
                public string _notes = "memo";
                public int _selected = 1;
                public readonly List<string> Log = new();

                private void OnInputAfter() => Log.Add("after:" + _text);
                private void OnExplicitChange(in UiEvent e) => Log.Add("explicit:" + _text);
                private void OnNotesAfter() => Log.Add("notes:" + _notes);
                private void OnExplicitInput(in UiEvent e) => Log.Add("notes-explicit:" + _notes);
                private void OnPickerAfter() => Log.Add("picker-after:" + _selected);
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunB2([
            ("CustomPicker.ravia", customPickerMarkup),
            ("BindHost.ravia", bindHostMarkup),
        ]);
        Assert.Empty(result.Diagnostics);

        Assembly asm = EmitAssembly(output);
        Type hostType = asm.GetType("TestB2.BindHost")!;
        Type pickerType = asm.GetType("TestB2.CustomPicker")!;
        var comp = (RaviaComponent)Activator.CreateInstance(hostType)!;

        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(comp);
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
        b.AttachContext(default, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();

        // Locate TextInput and TextArea nodes and dispatch Change / Input events!
        int textInputSlot = -1;
        uint textInputKey = 0;
        int textAreaSlot = -1;
        uint textAreaKey = 0;
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if ((nodes[i].InteractionFlags & InteractionFlags.KeyInput) != 0)
            {
                if (textInputSlot < 0)
                {
                    textInputSlot = nodes[i].EventSlotId;
                    textInputKey = nodes[i].StableKey;
                }
                else
                {
                    textAreaSlot = nodes[i].EventSlotId;
                    textAreaKey = nodes[i].StableKey;
                }
            }
        }

        Assert.True(textInputSlot > 0);
        Assert.True(textAreaSlot > 0);

        host.TextInputStates.SetTextUtf8(rootId, textInputKey, "hello"u8, host);
        host.DispatchEvent(rootId, textInputSlot, new UiEvent(UiEventKind.Change, stableKey: textInputKey));
        host.TextInputStates.SetTextUtf8(rootId, textAreaKey, "updated"u8, host);
        host.DispatchEvent(rootId, textAreaSlot, new UiEvent(UiEventKind.Input, stableKey: textAreaKey));

        object pickerInst = hostType.GetField("_picker")!.GetValue(comp)!;
        pickerType.GetMethod("FirePick")!.Invoke(pickerInst, [42]);

        Assert.Equal("hello", (string)hostType.GetField("_text")!.GetValue(comp)!);
        Assert.Equal("updated", (string)hostType.GetField("_notes")!.GetValue(comp)!);
        Assert.Equal(42, (int)hostType.GetField("_selected")!.GetValue(comp)!);

        var log = (List<string>)hostType.GetField("Log")!.GetValue(comp)!;
        Assert.Contains("after:hello", log);
        Assert.Contains("explicit:hello", log);
        Assert.Contains("notes:updated", log);
        Assert.Contains("notes-explicit:updated", log);
        Assert.Contains("picker-after:42", log);

        // Diagnostics: orphan modifiers, unknown modifier, Task/ValueTask :after -> RAV027; lambda -> RAV020.
        (GeneratorDriverRunResult badBind, _) = RunB2([("BadBind.ravia", """
            @namespace TestB2
            @using System.Threading.Tasks
            @using Ravia

            <Col>
                <TextInput @bind-Value:after="SyncAfter" />
                <TextInput @bind-Value:event="OnChange" />
                <TextInput @bind-Value="_a" @bind-Value:bogus="SyncAfter" />
                <TextInput @bind-Value="_b" @bind-Value:after="TaskAfter" />
                <TextInput @bind-Value="_c" @bind-Value:after="ValueTaskAfter" />
                <TextInput @bind-Value="_d" @bind-Value:after="() => SyncAfter()" />
            </Col>

            @code {
                private string _a = "";
                private string _b = "";
                private string _c = "";
                private string _d = "";
                private void SyncAfter() { }
                private Task TaskAfter() => Task.CompletedTask;
                private ValueTask ValueTaskAfter() => ValueTask.CompletedTask;
            }
            """)]);
        Assert.True(badBind.Diagnostics.Count(d => d.Id == "RAV027") >= 5);
        Assert.Contains(badBind.Diagnostics, d => d.Id == "RAV020");
    }

    [Fact]
    public void KeyedEventTable_TwoAndThreeArgValueTupleLambdas()
    {
        const string gridMarkup = """
            @namespace TestB2
            @using Ravia
            @typeparam TItem

            <Col Class="gap-1">
                @for (int i = 0; i < Items.Length; i++)
                {
                    <Button @key="i" OnClick="() => Pick(Items[i], i)">Pick</Button>
                }
                <Button OnClick="() => PickByte(_byteVal, 9)">ByteConv</Button>
                <Button OnClick="e => GridClick(1, 2, 3, e)">Grid</Button>
                <RichText>
                    <Span OnClick="() => Pick(Items[0], 99)">RichSpan</Span>
                </RichText>
            </Col>

            @code {
                [Parameter] public TItem[] Items { get; set; } = System.Array.Empty<TItem>();
                private byte _byteVal = 7;

                public TItem? LastPicked;
                public int LastIndex = -1;
                public int ByteSum;
                public int GridSum;
                public uint LastEventKey;

                private void Pick(TItem item, int index)
                {
                    LastPicked = item;
                    LastIndex = index;
                }

                private void PickByte(int a, int b) => ByteSum = a + b;

                private void GridClick(int s, int r, int c, in UiEvent e)
                {
                    GridSum = s * 100 + r * 10 + c;
                    LastEventKey = e.StableKey;
                }
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunB2([("GridHost.ravia", gridMarkup)]);
        Assert.Empty(result.Diagnostics);

        string gen = result.GeneratedTrees.Single().GetText().ToString();
        Assert.Contains("new global::System.ValueTuple<", gen, StringComparison.Ordinal);
        Assert.DoesNotContain("static readonly", gen, StringComparison.Ordinal);

        Assembly asm = EmitAssembly(output);
        Type openGrid = asm.GetType("TestB2.GridHost`1")!;
        Assert.DoesNotContain(openGrid.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public), t => t.Name.Contains("DisplayClass", StringComparison.Ordinal));

        Type closedGrid = openGrid.MakeGenericType(typeof(string));
        var comp = (RaviaComponent)Activator.CreateInstance(closedGrid)!;
        closedGrid.GetProperty("Items")!.SetValue(comp, new[] { "first", "second" });

        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(comp);

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        RenderOnce();

        var buttonSlots = new List<(int Slot, uint Key)>();
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].EventSlotId > 0 && (nodes[i].InteractionFlags & InteractionFlags.Clickable) != 0)
            {
                buttonSlots.Add((nodes[i].EventSlotId, nodes[i].StableKey));
            }
        }

        // 2 item buttons + 1 byte conv button + 1 grid button = 4 clickable buttons
        Assert.Equal(4, buttonSlots.Count);

        host.DispatchEvent(rootId, buttonSlots[1].Slot, new UiEvent(UiEventKind.Click, stableKey: buttonSlots[1].Key));
        Assert.Equal("second", (string?)closedGrid.GetField("LastPicked")!.GetValue(comp));
        Assert.Equal(1, (int)closedGrid.GetField("LastIndex")!.GetValue(comp)!);

        host.DispatchEvent(rootId, buttonSlots[2].Slot, new UiEvent(UiEventKind.Click, stableKey: buttonSlots[2].Key));
        Assert.Equal(16, (int)closedGrid.GetField("ByteSum")!.GetValue(comp)!);

        host.DispatchEvent(rootId, buttonSlots[3].Slot, new UiEvent(UiEventKind.Click, stableKey: buttonSlots[3].Key));
        Assert.Equal(123, (int)closedGrid.GetField("GridSum")!.GetValue(comp)!);
        Assert.Equal(buttonSlots[3].Key, (uint)closedGrid.GetField("LastEventKey")!.GetValue(comp)!);

        // RichText Span click dispatch
        uint richTextKey = 0;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.RichText)
            {
                richTextKey = nodes[i].StableKey;
                break;
            }
        }

        ReadOnlySpan<RichTextSpan> spans = arena.ActiveRichTextSpans;
        int spanSlot = -1;
        int spanIdx = -1;
        for (int i = 0; i < spans.Length; i++)
        {
            if (spans[i].LinkId > 0)
            {
                spanSlot = spans[i].LinkId;
                spanIdx = i;
                break;
            }
        }

        Assert.True(spanSlot > 0);
        Assert.NotEqual(0u, richTextKey);
        uint spanKey = FrameBuilder.ComputeSpanStableKey(richTextKey, spanIdx);
        host.DispatchEvent(rootId, spanSlot, new UiEvent(UiEventKind.Click, stableKey: spanKey));
        Assert.Equal("first", (string?)closedGrid.GetField("LastPicked")!.GetValue(comp));
        Assert.Equal(99, (int)closedGrid.GetField("LastIndex")!.GetValue(comp)!);

        // Re-render multiple times to verify free-list slot recycling works cleanly.
        for (int f = 0; f < 5; f++)
        {
            host.MarkComponentDirty(rootId);
            RenderOnce();
        }

        // Reject 4-arg and misplaced `e` lambdas with RAV028.
        (GeneratorDriverRunResult badKeyed, _) = RunB2([("BadKeyed.ravia", """
            @namespace TestB2
            @using Ravia
            <Col>
                <Button OnClick="() => Four(1, 2, 3, 4)">Four</Button>
                <Button OnClick="e => BadOrder(e, 1)">BadOrder</Button>
            </Col>
            @code {
                private void Four(int a, int b, int c, int d) { }
                private void BadOrder(in UiEvent e, int a) { }
            }
            """)]);
        Assert.Equal(2, badKeyed.Diagnostics.Count(d => d.Id == "RAV028"));
    }

    [Fact]
    public void MultipleTypeParams_CrossReferencedConstraint_And_NestedGenericChild()
    {
        const string pairMarkup = """
            @namespace TestB2
            @using System
            @using Ravia
            @typeparam TKey
            @typeparam TValue where TValue : IComparable<TKey>

            <Text>@(Key?.ToString() ?? "") : @(Val?.ToString() ?? "")</Text>

            @code {
                [Parameter] public TKey? Key { get; set; }
                [Parameter] public TValue? Val { get; set; }
            }
            """;

        const string innerMarkup = """
            @namespace TestB2
            @using Ravia
            @typeparam T

            <Text>INNER:@(Value?.ToString() ?? "")</Text>

            @code {
                [Parameter] public T? Value { get; set; }
            }
            """;

        const string outerMarkup = """
            @namespace TestB2
            @using Ravia
            @typeparam T

            <Col>
                <Inner T="T" Value="@Item" />
            </Col>

            @code {
                [Parameter] public T? Item { get; set; }
            }
            """;

        const string hostMarkup = """
            @namespace TestB2
            @using Ravia

            <Col>
                <PairView TKey="int" TValue="int" Key="@_k" Val="@_v" />
                <Outer T="string" Item="@_s" />
            </Col>

            @code {
                private int _k = 5;
                private int _v = 10;
                private string _s = "nested-ok";
            }
            """;

        (GeneratorDriverRunResult result, Compilation output) = RunB2([
            ("PairView.ravia", pairMarkup),
            ("Inner.ravia", innerMarkup),
            ("Outer.ravia", outerMarkup),
            ("Host.ravia", hostMarkup),
        ]);
        Assert.Empty(result.Diagnostics);

        Assembly asm = EmitAssembly(output);
        var comp = (RaviaComponent)Activator.CreateInstance(asm.GetType("TestB2.Host")!)!;
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(comp);
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
        b.AttachContext(default, host);
        host.RenderRoot(ref b, rootId);

        var texts = new List<string>();
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text)
            {
                texts.Add(System.Text.Encoding.UTF8.GetString(arena.ActiveUtf8Bytes.Slice((int)nodes[i].TextUtf8Offset, (int)nodes[i].TextUtf8Length)));
            }
        }

        Assert.Contains("5 : 10", texts);
        Assert.Contains("INNER:nested-ok", texts);
    }

    [Fact]
    public void Round1ReviewRegressions_ZeroGcCompiledPicker_PreviewArity_CtorInterfaces_PopoverRef_StaticAsyncAfter()
    {
        // 1. Non-generic SameName.ravia with [RaviaPreview] coexisting with generic SameName<T> in C# -> ZERO false RAV030!
        //    Also test generic DI optional param default substitution (T? opt = default(T)).
        const string extraCs = SharedBaseCs + """
            namespace TestB2
            {
                public sealed class SameName<T> : RaviaComponent
                {
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
                }

                public sealed class OptDiGeneric<T> : RaviaComponent
                {
                    public T? InjectedDefault { get; }
                    public OptDiGeneric(T? opt = default(T)) => InjectedDefault = opt;
                    public override void Render(scoped ref FrameBuilder b, ComponentId selfId) { }
                }
            }
            """;

        const string sameNamePreview = """
            @namespace TestB2
            @using Ravia
            @attribute [RaviaPreview]
            <Box><Text>NonGenericPreview</Text></Box>
            """;

        // 2. Interface-based IReadOnlyList<TItem> generic picker + new List<int> / new int[2] / Array.Empty<string>() inference
        //    + Popover @ref auto-clear + 0 B steady-state GC on compiled Picker<int>!
        const string listPickerMarkup = """
            @namespace TestB2
            @using System
            @using System.Collections.Generic
            @using Ravia
            @typeparam TItem where TItem : IEquatable<TItem>

            <Col Class="gap-1">
                @if (Items is not null)
                {
                    @for (int i = 0; i < Items.Count; i++)
                    {
                        <Button @key="i" OnClick="() => Pick(Items[i], i)">
                            @if (ItemTemplate.HasValue)
                            {
                                @ItemTemplate(Items[i])
                            }
                        </Button>
                    }
                }
            </Col>

            @code {
                [Parameter] public IReadOnlyList<TItem>? Items { get; set; }
                [Parameter] public RenderFragment<TItem> ItemTemplate { get; set; }
                [Parameter] public RaviaCallback<TItem> SelectedChanged { get; set; }

                private void Pick(TItem item, int idx) => SelectedChanged.Invoke(item);
            }
            """;

        const string popChildMarkup = """
            @namespace TestB2
            @using Ravia
            <Text>InPopover</Text>
            """;

        const string regHostMarkup = """
            @namespace TestB2
            @using System
            @using System.Collections.Generic
            @using Ravia

            <Col Class="gap-1">
                <ListPicker @ref="_intPicker" Items="@_intArr" SelectedChanged="OnIntPicked">
                    <ItemTemplate Context="n"><Text>@n</Text></ItemTemplate>
                </ListPicker>
                <ListPicker Items="@(new List<int> { 1, 2 })">
                    <ItemTemplate Context="v"><Text>L:@v</Text></ItemTemplate>
                </ListPicker>
                <ListPicker Items="@(new int[2] { 3, 4 })">
                    <ItemTemplate Context="a"><Text>A:@a</Text></ItemTemplate>
                </ListPicker>
                <ListPicker Items="@(Array.Empty<string>())">
                    <ItemTemplate Context="s"><Text>S:@s</Text></ItemTemplate>
                </ListPicker>
                <OptDiGeneric T="int" />
                <Popover Open="@ShowPop">
                    <PopChild @ref="_popRef" />
                </Popover>
            </Col>

            @code {
                public ListPicker<int>? _intPicker;
                public PopChild? _popRef;
                public bool ShowPop = true;
                public int LastInt;
                private readonly int[] _intArr = [10, 20];

                private void OnIntPicked(int n)
                {
                    LastInt = n;
                    StateHasChanged();
                }

                public void SetShowPop(bool open)
                {
                    ShowPop = open;
                    StateHasChanged();
                }
            }
            """;

        (GeneratorDriverRunResult res, Compilation compOut) = RunB2([
            ("SameName.ravia", sameNamePreview),
            ("ListPicker.ravia", listPickerMarkup),
            ("PopChild.ravia", popChildMarkup),
            ("RegHost.ravia", regHostMarkup),
        ], extraCs: extraCs);

        Assert.Empty(res.Diagnostics);
        Assembly asm = EmitAssembly(compOut);

        Type hostType = asm.GetType("TestB2.RegHost")!;
        var comp = (RaviaComponent)Activator.CreateInstance(hostType)!;
        using var arena = new FrameArena();
        var host = new ComponentHost();
        ComponentId rootId = host.MountRoot(comp);

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        // Popover @ref capture & auto-clear when Open flips false.
        RenderOnce();
        Assert.NotNull(hostType.GetField("_popRef")!.GetValue(comp));
        hostType.GetMethod("SetShowPop")!.Invoke(comp, [false]);
        RenderOnce();
        Assert.Null(hostType.GetField("_popRef")!.GetValue(comp));

        // 0 B steady-state GC check on compiled .ravia Picker<int> + 2-arg keyed click + re-render!
        // Use a dedicated compiled host containing only `_intPicker` (without `new List<int>` in markup) for exact 0 B measurement.
        const string zeroGcHostMarkup = """
            @namespace TestB2
            @using Ravia

            <ListPicker @ref="_intPicker" Items="@_nums" SelectedChanged="OnPicked">
                <ItemTemplate Context="n"><Text>@n</Text></ItemTemplate>
            </ListPicker>

            @code {
                public ListPicker<int>? _intPicker;
                public int Selected;
                private readonly int[] _nums = [11, 22];

                private void OnPicked(int n)
                {
                    Selected = n;
                    StateHasChanged();
                }
            }
            """;

        (GeneratorDriverRunResult zRes, Compilation zOut) = RunB2([
            ("ListPicker.ravia", listPickerMarkup),
            ("ZeroGcCompiledHost.ravia", zeroGcHostMarkup),
        ], extraCs: extraCs);
        Assert.Empty(zRes.Diagnostics);
        Assembly zAsm = EmitAssembly(zOut);
        var zComp = (RaviaComponent)Activator.CreateInstance(zAsm.GetType("TestB2.ZeroGcCompiledHost")!)!;
        using var zArena = new FrameArena();
        var zHost = new ComponentHost();
        ComponentId zRootId = zHost.MountRoot(zComp);

        void RenderZ()
        {
            zHost.BeginRenderFrame();
            FrameBuilder zb = zArena.BeginFrame(800f, 600f, 1f);
            zb.AttachContext(default, zHost);
            zHost.RenderRoot(ref zb, zRootId);
            zHost.PruneUnvisitedChildren();
        }

        RenderZ();
        var zPicker = (RaviaComponent)zAsm.GetType("TestB2.ZeroGcCompiledHost")!.GetField("_intPicker")!.GetValue(zComp)!;
        ComponentId zPickerId = zPicker.Id;
        int zSlot = 0;
        uint zKey0 = 0;
        uint zKey1 = 0;
        int found = 0;
        ReadOnlySpan<ElementNode> zNodes = zArena.ActiveNodes;
        for (int i = 0; i < zNodes.Length; i++)
        {
            if (zNodes[i].ComponentId == zPickerId.Value && zNodes[i].EventSlotId > 0)
            {
                zSlot = zNodes[i].EventSlotId;
                if (found == 0) zKey0 = zNodes[i].StableKey;
                else if (found == 1) zKey1 = zNodes[i].StableKey;
                found++;
            }
        }

        Assert.True(zSlot > 0 && zKey0 != 0 && zKey1 != 0);
        bool zFlip = false;
        for (int w = 0; w < 4; w++)
        {
            zFlip = !zFlip;
            zHost.DispatchEvent(zPickerId, zSlot, new UiEvent(UiEventKind.Click, stableKey: zFlip ? zKey0 : zKey1));
            RenderZ();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int m = 0; m < 10; m++)
        {
            zFlip = !zFlip;
            zHost.DispatchEvent(zPickerId, zSlot, new UiEvent(UiEventKind.Click, stableKey: zFlip ? zKey0 : zKey1));
            RenderZ();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);

        // 3. Reject `@inherits RaviaComponent, IBaseMarker` (comma at angleDepth == 0) with RAV048,
        //    and reject `private static Task SaveAsync()` on `@bind-Value:after` with RAV027!
        (GeneratorDriverRunResult badComma, _) = RunB2([("BadComma.ravia", """
            @namespace TestB2
            @inherits RaviaComponent, IBaseMarker
            <Box />
            """)], extraCs: extraCs);
        Assert.Contains(badComma.Diagnostics, d => d.Id == "RAV048");

        (GeneratorDriverRunResult badStaticAsync, _) = RunB2([("BadStaticAsync.ravia", """
            @namespace TestB2
            @using System.Threading.Tasks
            @using Ravia
            <TextInput @bind-Value="_val" @bind-Value:after="SaveAsync" />
            @code {
                private string _val = "";
                private static Task SaveAsync() => Task.CompletedTask;
            }
            """)], extraCs: extraCs);
        Assert.Contains(badStaticAsync.Diagnostics, d => d.Id == "RAV027");
    }
}
