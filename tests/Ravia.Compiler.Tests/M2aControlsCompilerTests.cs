using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Ravia.Compiler.Tests;

public sealed class M2aControlsCompilerTests
{
    [Fact]
    public void M2aControls_CompileCleanly_EnforceHotReloadRules_AndSupportAllAttributes()
    {
        const string razor = """
            @namespace TestApp
            @using Ravia
            <Col Class="w-full h-full p-2 gap-y-2 overflow-x-hidden overflow-y-scroll bg-app">
                <Row Class="w-full gap-x-2 overflow-x-scroll overflow-y-hidden">
                    <TextInput Class="flex-1 h-[32px] px-2 bg-selection border border-subtle"
                               Placeholder="Type here"
                               Value="@_controlled"
                               IsPassword="false"
                               ReadOnly="false"
                               OnInput="OnSearchInput(e)"
                               OnChange="OnSearchChange"
                               OnSubmit="OnSearchSubmit"
                               OnFocus="OnSearchFocus"
                               OnBlur="OnSearchBlur"
                               OnKeyDown="OnSearchKey(e)" />
                    <TextInput Class="w-[120px] h-[32px] bg-scrollbar-thumb overflow-x-visible overflow-y-visible"
                               Placeholder="@_dynamicPlaceholder"
                               IsPassword="true"
                               ReadOnly="true" />
                    <Button Class="px-3 py-1 bg-accent" OnClick="Toggle">
                        Open
                        <Tooltip Class="px-2 py-1 bg-surface-elevated" Placement="BottomEnd" Offset="8">
                            Tooltip hint
                        </Tooltip>
                        <Popover Open="@_open" Placement="RightCenter" Offset="6" CloseOnOutsideClick="true" TrapFocus="true" OnClose="OnClosePopover"
                                 Class="w-[160px] p-2 bg-surface-elevated">
                            <Text Class="text-primary">Inside popover</Text>
                        </Popover>
                    </Button>
                </Row>

                <ScrollView Class="w-full flex-1 overflow-scroll" Direction="Both" ShowScrollbar="false" OnScroll="OnScrolled(e)">
                    <Virtualize Items="_items" ItemSize="44" Overscan="4" ResetKey="@_ver" Context="entry">
                        <Row @key="entry" Class="w-full h-[44px]">
                            <Text>@($"Row {entry}")</Text>
                        </Row>
                    </Virtualize>
                </ScrollView>

                <ScrollView Class="w-full h-[120px]" Direction="Horizontal" ShowScrollbar="true">
                    <Virtualize Items="@_items">
                        <Text>@($"DefaultCtx {context}")</Text>
                    </Virtualize>
                </ScrollView>
            </Col>
            @code {
                private int[] _items = [1, 2, 3];
                private string _controlled = "init";
                private string _dynamicPlaceholder = "Dynamic...";
                private bool _open = true;
                private int _ver = 1;
                private void Toggle() => _open = !_open;
                private void OnClosePopover() => _open = false;
                private void OnSearchInput(in UiEvent e) { _ = e; }
                private void OnSearchChange() { }
                private void OnSearchSubmit() { }
                private void OnSearchFocus() { }
                private void OnSearchBlur() { }
                private void OnSearchKey(in UiEvent e) { _ = e; }
                private void OnScrolled(in UiEvent e) { _ = e; }
            }
            """;

        CSharpParseOptions parseOpts = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        CSharpCompilation comp = RazorParserTests.CreateBaseCompilation();
        var texts = ImmutableArray.Create<AdditionalText>(
            new RazorParserTests.InMemoryAdditionalText("/proj/M2aView.razor", razor));
        var opts = new RazorParserTests.TestAnalyzerConfigOptionsProvider("TestApp", "/proj");

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new RaviaRazorGenerator().AsSourceGenerator()],
            additionalTexts: texts,
            parseOptions: parseOpts,
            optionsProvider: opts);

        driver = driver.RunGeneratorsAndUpdateCompilation(comp, out Compilation outComp, out ImmutableArray<Diagnostic> genDiags);
        Assert.Empty(genDiags);

        string generated = driver.GetRunResult().GeneratedTrees.Single().ToString();
        Diagnostic[] compErrors = outComp.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        Assert.True(compErrors.Length == 0, string.Join("\n", compErrors.Select(d => d.ToString())) + "\n--- GENERATED ---\n" + generated);

        // Hot Reload invariants: static style methods, DispatchEvent switch, zero static fields or lambdas in Render/Dispatch.
        Assert.Contains("private static global::Ravia.Style Style_", generated);
        Assert.DoesNotContain("static readonly", generated);
        Assert.Contains("public override void DispatchEvent(int slotId, in global::Ravia.UiEvent e)", generated);
        int styleIdx = generated.IndexOf("private static global::Ravia.Style Style_", StringComparison.Ordinal);
        Assert.DoesNotContain("=>", generated.Substring(0, styleIdx));

        // Verify M2a control emissions & Tailwind tokens.
        Assert.Contains("b.OpenScrollView(", generated);
        Assert.Contains("b.CloseScrollView();", generated);
        Assert.Contains("b.BeginVirtualize(", generated);
        Assert.Contains("b.BeginVirtualizeItem(", generated);
        Assert.Contains("b.EndVirtualizeItem();", generated);
        Assert.Contains("b.EndVirtualize(in ", generated);
        Assert.Contains("global::Ravia.RaviaVirtualize.Count(", generated);
        Assert.Contains("b.TextInput(", generated);
        Assert.Contains("b.TextInputWithPlaceholder(", generated);
        Assert.Contains("b.OpenOverlay(", generated);
        Assert.Contains("b.CloseOverlay();", generated);
        Assert.Contains("ThemeColorId.Selection", generated);
        Assert.Contains("ThemeColorId.ScrollbarThumb", generated);
        Assert.Contains("OverflowY = global::Ravia.OverflowAxis.Scroll", generated);
        Assert.Contains("OverflowY = global::Ravia.OverflowAxis.Clip", generated);
        Assert.Contains("OverflowY = global::Ravia.OverflowAxis.Visible", generated);
        Assert.Contains("UiEventKind.Input", generated);
        Assert.Contains("UiEventKind.Change", generated);
        Assert.Contains("UiEventKind.Submit", generated);
        Assert.Contains("UiEventKind.Close", generated);
        // Tooltip auto-adds Hoverable on parent Button and gates on IsHovered || IsFocused.
        Assert.Contains("InteractionFlags.Hoverable", generated);
        Assert.Contains("b.IsHovered(selfId.Value,", generated);
        Assert.Contains("b.IsFocused(selfId.Value,", generated);
    }

    [Fact]
    public void M2aControls_Diagnostics_ValidateMissingRequiredAttrsInvalidEnumsOrphanTooltipAndReservedTags()
    {
        // Missing Items & invalid Context on <Virtualize>, missing Open on <Popover>, invalid Direction/Placement, orphan <Tooltip>.
        GeneratorDriverRunResult bad = RazorParserTests.RunGenerator("BadM2a.razor", """
            <Tooltip Class="p-1">Orphan</Tooltip>
            """);
        Assert.Contains(bad.Diagnostics, d => d.Id == "RAV004");

        GeneratorDriverRunResult badAttrs = RazorParserTests.RunGenerator("BadM2aAttrs.razor", """
            <Col>
                <ScrollView Direction="Diagonal" ShowScrollbar="maybe">
                    <Virtualize ItemSize="notnum" Overscan="nope" Context="123bad">
                        <Text>Hi</Text>
                    </Virtualize>
                </ScrollView>
                <Popover Placement="Nowhere" Offset="big" CloseOnOutsideClick="nah" TrapFocus="nah">
                    <Text>Pop</Text>
                </Popover>
                <TextInput IsPassword="nah" ReadOnly="nah" />
            </Col>
            """);
        Assert.True(badAttrs.Diagnostics.Count(d => d.Id == "RAV004") >= 8);

        // RAV005 retained on M3b/M3c primitives (<NativeHost>, <Video>, <MapView>, <MapMarker>); <GpuViewport> unlocked in M3a.
        GeneratorDriverRunResult reserved = RazorParserTests.RunGenerator("ReservedM2a.razor", """
            <Col>
                <NativeHost />
                <Video />
                <MapView />
            </Col>
            """);
        Assert.Equal(3, reserved.Diagnostics.Count(d => d.Id == "RAV005"));

        // Regression (carbon-r1): overflow-x-* preserves shorthand overflow-hidden & variant overflow-y-*,
        // @if-wrapped <Tooltip> adds Hoverable to parent, direct <Tooltip> inside <Virtualize> diagnoses RAV004,
        // and <Virtualize ResetKey> validates empty (RAV004) + IJSRuntime (RAV002).
        GeneratorDriverRunResult regOk = RazorParserTests.RunGenerator("Round1CompilerReg.razor", """
            @namespace TestApp
            @using Ravia
            <Col Class="overflow-hidden overflow-x-visible">
                <Row Class="overflow-y-scroll hover:overflow-x-hidden">
                    @if (_err)
                    {
                        <Tooltip Class="p-1">Err</Tooltip>
                    }
                </Row>
                <TextInput @key="_k" Class="p-1" />
            </Col>
            @code {
                private bool _err = true;
                private uint _k = 42u;
            }
            """);
        Assert.Empty(regOk.Diagnostics);
        string regSrc = Assert.Single(regOk.GeneratedTrees).ToString();
        int n0Start = regSrc.IndexOf("private static global::Ravia.Style Style_N0()", StringComparison.Ordinal);
        int n0End = regSrc.IndexOf("};", n0Start, StringComparison.Ordinal);
        string n0Body = regSrc.Substring(n0Start, n0End - n0Start);
        Assert.Contains("Overflow = global::Ravia.OverflowMode.Visible", n0Body);
        Assert.Contains("OverflowY = global::Ravia.OverflowAxis.Clip", n0Body);
        int n1hStart = regSrc.IndexOf("private static global::Ravia.Style Style_N1_Hover", StringComparison.Ordinal);
        int n1hEnd = regSrc.IndexOf("};", n1hStart, StringComparison.Ordinal);
        Assert.Contains("s.OverflowY", regSrc.Substring(n1hStart, n1hEnd - n1hStart));
        Assert.Contains("InteractionFlags.Hoverable", regSrc);
        Assert.Contains("userKey: global::Ravia.RaviaKeys.ToUserKey(_k)", regSrc);

        GeneratorDriverRunResult regErr = RazorParserTests.RunGenerator("Round1CompilerErr.razor", """
            <ScrollView>
                <Virtualize Items="_xs" ResetKey="">
                    <Tooltip>Bad</Tooltip>
                </Virtualize>
                <Virtualize Items="_xs" ResetKey="IJSRuntime.Invoke()">
                    <Text>Hi</Text>
                </Virtualize>
            </ScrollView>
            """);
        Assert.True(regErr.Diagnostics.Count(d => d.Id == "RAV004") >= 2);
        Assert.Contains(regErr.Diagnostics, d => d.Id == "RAV002");
    }
}
