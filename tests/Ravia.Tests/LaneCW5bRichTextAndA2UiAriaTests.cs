using System.Reflection;
using System.Text;
using Ravia.A2Ui;
using Ravia.A2Ui.Video;
using Ravia.RichText;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

[A2UiCatalog("urn:ravia:c5b-test", Title = "C5b SourceGen Catalog", Description = "AOT source-generated custom widget for C5b tests.")]
public static partial class LaneCW5bGeneratedCatalog;

[A2UiCatalogComponent("urn:ravia:c5b-test", "BadgeCounter", Description = "Source-generated badge counter with 2-way value")]
public sealed class LaneCW5bBadgeCounterWidget : RaviaComponent
{
    private const uint RootKey = 1u;
    private const ushort ClickSlot = 1;

    [Parameter]
    [A2UiProp("label", Required = true)]
    public string Label { get; set; } = string.Empty;

    [Parameter]
    [A2UiProp("count", TwoWay = true)]
    public int Count { get; set; }

    [Parameter]
    public RaviaCallback<int> CountChanged { get; set; }

    private static readonly KeyedEventThunk<int> s_onClick = static (owner, _, in _) =>
        ((LaneCW5bBadgeCounterWidget)owner).Increment();

    private void Increment() => CountChanged.Invoke(Count + 1);

    public override void DispatchEvent(int slotId, in UiEvent e) => _ = InvokeKeyedEvent(slotId, in e);

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style style = FrameBuilder.ButtonDefaultStyle with { MinHeight = Dimension.Px(36f), Padding = new Edges(6f, 12f, 6f, 12f) };
        uint idx = b.OpenButton(in style, selfId.Value, RootKey, InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable, ClickSlot);
        b.SetAccessibilityLabel(idx, selfId.Value, RootKey, Label);
        b.SetTestId(idx, selfId.Value, RootKey, "c5b-gen-badge");
        b.BindKeyedEvent(selfId, RootKey, ClickSlot, UiEventKind.Click, 0, s_onClick);
        _ = b.Text(Style.Default with { FontSize = 13f }, $"{Label}: {Count}");
        b.CloseButton();
    }
}

/// <summary>
/// Wave 5C Slice C5b (<c>M12c.2</c>) core Accessibility v2, keyboard single-activation,
/// RTL mirroring, source-generated custom catalog, <c>RaviaVideoMediaAdapter</c>, zero-Web-dependency,
/// and <c>0 B</c> steady-state GC tests (Must-Fail Rows #1, #2, #3, #4, #6, #7, #8).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneCW5bRichTextAndA2UiAriaTests
{
    private sealed class RichEditorHost : RaviaComponent
    {
        public RichDocument Document { get; set; } = new();
        public bool ReadOnly { get; set; }
        public string? AriaLabel { get; set; } = "Release notes editor";
        public string? TestId { get; set; } = "c5b-rt-root";
        public bool ForceChildRender { get; set; }
        public RichTextEditor? Editor { get; private set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out RichTextEditor? editor, out ComponentId childId))
            {
                editor = new RichTextEditor();
                childId = b.MountChild(selfId, 1u, 1u, editor);
                Editor = editor;
            }

            bool changed = ForceChildRender ||
                           !ReferenceEquals(editor.Document, Document) ||
                           editor.ReadOnly != ReadOnly ||
                           !string.Equals(editor.AriaLabel, AriaLabel, StringComparison.Ordinal) ||
                           !string.Equals(editor.TestId, TestId, StringComparison.Ordinal);
            if (changed)
            {
                editor.Document = Document;
                editor.ReadOnly = ReadOnly;
                editor.AriaLabel = AriaLabel;
                editor.TestId = TestId;
            }

            b.RenderChild(editor, childId, paramsChanged: changed);
        }
    }

    private sealed class A2UiHost : RaviaComponent
    {
        public A2UiSession Session { get; set; } = null!;
        public string SurfaceId { get; set; } = "s1";
        public string? AriaLabel { get; set; } = "Agent workspace";
        public string? TestId { get; set; } = "c5b-surface";
        public bool IsRtl { get; set; }
        public bool ForceChildRender { get; set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            using DirectionScope dirScope = IsRtl ? b.PushDirection(TextDirection.Rtl) : default;

            if (!b.TryGetChild(selfId, 1u, 1u, out A2UiSurface? surface, out ComponentId childId))
            {
                surface = new A2UiSurface();
                childId = b.MountChild(selfId, 1u, 1u, surface);
            }

            bool changed = ForceChildRender ||
                           !ReferenceEquals(surface.Session, Session) ||
                           !string.Equals(surface.SurfaceId, SurfaceId, StringComparison.Ordinal) ||
                           !string.Equals(surface.AriaLabel, AriaLabel, StringComparison.Ordinal) ||
                           !string.Equals(surface.TestId, TestId, StringComparison.Ordinal);
            if (changed)
            {
                surface.Session = Session;
                surface.SurfaceId = SurfaceId;
                surface.AriaLabel = AriaLabel;
                surface.TestId = TestId;
            }

            b.RenderChild(surface, childId, paramsChanged: changed);
        }
    }

    private static AccessibilityNode[] BuildA11yNodes<T>(RaviaTestHost<T> host) where T : RaviaComponent
    {
        InteractionSnapshot snap = default;
        return AccessibilityTreeBuilder.Build(host.Arena, host.ComponentHost, in snap).Nodes.ToArray();
    }

    private static bool FocusNode<T>(RaviaTestHost<T> host, uint componentId, uint stableKey) where T : RaviaComponent =>
        host.Controller.PerformAccessibilityFocus(componentId, stableKey);

    private static bool SendKeyDown<T>(RaviaTestHost<T> host, KeyCode key, KeyModifiers modifiers = KeyModifiers.None) where T : RaviaComponent =>
        host.Controller.HandleKeyDown(key, modifiers);

    // ───────────────────────────── Must-Fail Row #1 & #2 ─────────────────────────────
    [Fact]
    public void RichTextEditor_AriaV2_SemanticToolbar_Headings_ReadOnly_And_NoDoubleFireShortcuts()
    {
        RichDocument doc = RichDocumentHtmlCodec.FromHtml(
            "<h1>Heading One</h1><h2>Heading Two</h2><h3>Heading Three</h3><p>Hello <strong>World</strong></p><ol><li>Item one</li></ol>");
        doc.Selection = new RichDocumentSelection(new RichDocumentPosition(3, 0), new RichDocumentPosition(3, 5));

        var scene = new RichEditorHost { Document = doc };
        using RaviaTestHost<RichEditorHost> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 720f, LogicalHeight = 480f, PlatformPrimaryModifier = KeyModifiers.Meta });
        _ = host.PumpAndSettle();

        AccessibilityNode[] nodes = BuildA11yNodes(host);

        // Root container (Group) + editable body surface (TextInput), explicit label, zero ValueUtf8 (prevents WebFrameArenaTranslator GC / invalid aria-valuetext).
        AccessibilityNode root = Assert.Single(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Release notes editor");
        AccessibilityNode body = Assert.Single(nodes, n => n.Role == AccessibilityRole.TextInput && n.Label == "Release notes editor");
        Assert.Null(body.Value);
        Assert.Equal(AccessibilityStates.None, body.States & AccessibilityStates.Disabled);

        // Toolbar group + semantic <button> buttons with descriptive labels and Selected/Disabled states (zero ValueUtf8).
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Formatting toolbar");
        AccessibilityNode boldBtn = Assert.Single(nodes, n => n.Role == AccessibilityRole.Button && n.Label == "Bold");
        Assert.Null(boldBtn.Value);
        AccessibilityNode undoBtn = Assert.Single(nodes, n => n.Role == AccessibilityRole.Button && n.Label == "Undo");
        Assert.NotEqual(AccessibilityStates.None, undoBtn.States & AccessibilityStates.Disabled);
        Assert.Null(undoBtn.Value);

        // Heading blocks record Heading role + heading levels 1, 2, 3 in AccessibilityMetadata (projected to DOM role="heading" aria-level="1..3").
        var headingLevels = new HashSet<byte>();
        ReadOnlySpan<ElementNode> activeNodes = host.Arena.ActiveNodes;
        for (uint i = 0; i < (uint)activeNodes.Length; i++)
        {
            if (host.ComponentHost.AccessibilityMetadata.TryGetFullMetadataForNode(i, out _, out _, out bool hasRole, out AccessibilityRole role, out _) &&
                hasRole && role == AccessibilityRole.Heading &&
                host.ComponentHost.AccessibilityMetadata.TryGetV2MetadataForNode(i, out _, out byte level, out _, out _))
            {
                _ = headingLevels.Add(level);
            }
        }
        Assert.Contains((byte)1, headingLevels);
        Assert.Contains((byte)2, headingLevels);
        Assert.Contains((byte)3, headingLevels);

        // Focus editor surface & send Cmd+B once: ShortcutScope consumes it so HandleEditorKeyDown must NOT double-toggle!
        Assert.True(FocusNode(host, root.ComponentId, root.StableKey));
        _ = host.PumpAndSettle();
        Assert.False(doc.HasMark(RichInlineMarks.Bold, doc.Selection));

        _ = SendKeyDown(host, KeyCode.B, KeyModifiers.Meta);
        _ = host.PumpAndSettle();
        Assert.True(doc.HasMark(RichInlineMarks.Bold, doc.Selection));

        // Open link editor bar via Cmd+K -> formatting/undo shortcuts must be suspended while link editor is open!
        _ = SendKeyDown(host, KeyCode.K, KeyModifiers.Meta);
        _ = host.PumpAndSettle();
        Assert.True(scene.Editor!.IsLinkEditorOpen);
        AccessibilityNode[] linkNodes = BuildA11yNodes(host);
        Assert.Contains(linkNodes, n => n.Role == AccessibilityRole.Group && n.Label == "Edit link");
        Assert.Contains(linkNodes, n => n.Role == AccessibilityRole.Button && n.Label == "Apply link");
        Assert.Contains(linkNodes, n => n.Role == AccessibilityRole.Button && n.Label == "Remove link");
        Assert.Contains(linkNodes, n => n.Role == AccessibilityRole.Button && n.Label == "Cancel link edit");

        // Dispatch Cmd+B directly to EditorSurface while link editor is open -> must NOT mutate Bold!
        scene.Editor.DispatchEvent(
            RichTextEditor.EventSlotEditorSurface,
            new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.B, modifiers: (byte)KeyModifiers.Meta));
        Assert.True(doc.HasMark(RichInlineMarks.Bold, doc.Selection));

        // Cmd+K closes link editor cleanly.
        scene.Editor.DispatchEvent(
            RichTextEditor.EventSlotEditorSurface,
            new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.K, modifiers: (byte)KeyModifiers.Meta));
        Assert.False(scene.Editor.IsLinkEditorOpen);

        // Cmd+Z undoes exactly once (Bold removed).
        _ = SendKeyDown(host, KeyCode.Z, KeyModifiers.Meta);
        _ = host.PumpAndSettle();
        Assert.False(doc.HasMark(RichInlineMarks.Bold, doc.Selection));

        // EditorBodyKey directly accepts text input, UTF-8 insertion, and KeyDown events (HTML role="textbox" parity).
        Assert.True(scene.Editor.AcceptsTextInput(RichTextEditor.EditorBodyKey));
        doc.Selection = RichDocumentSelection.Collapsed(3, doc.GetBlock(3).LengthBytes);
        Assert.True(scene.Editor.HandleTextInput(RichTextEditor.EditorBodyKey, "!"u8));
        Assert.Contains("World!", doc.ToPlainText(), StringComparison.Ordinal);
        _ = host.PumpAndSettle();

        // ReadOnly mode uses Group role on body (so AccessibilityTreeBuilder descends into H1..H3 Heading nodes),
        // omits Disabled, and omits ValueUtf8.
        scene.ReadOnly = true;
        scene.TriggerRender();
        _ = host.PumpAndSettle();
        AccessibilityNode[] roNodes = BuildA11yNodes(host);
        Assert.DoesNotContain(roNodes, n => n.Role == AccessibilityRole.TextInput);
        Assert.Contains(roNodes, n => n.Role == AccessibilityRole.Heading && n.HeadingLevel == 1 && n.Label == "Heading One");
        Assert.Contains(roNodes, n => n.Role == AccessibilityRole.Heading && n.HeadingLevel == 2 && n.Label == "Heading Two");
        Assert.Contains(roNodes, n => n.Role == AccessibilityRole.Heading && n.HeadingLevel == 3 && n.Label == "Heading Three");
        AccessibilityNode roBody = Assert.Single(roNodes, n => n.StableKey == RichTextEditor.EditorBodyKey);
        Assert.Equal(AccessibilityRole.Group, roBody.Role);
        Assert.Equal(AccessibilityStates.None, roBody.States & AccessibilityStates.Disabled);
        Assert.Null(roBody.Value);
        Assert.False(scene.Editor.AcceptsTextInput(RichTextEditor.EditorBodyKey));

        // Zero-GC steady-state render check (including NumberedListItem!).
        scene.ReadOnly = false;
        scene.ForceChildRender = true;
        scene.TriggerRender();
        _ = host.PumpAndSettle();
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                scene.TriggerRender();
                _ = host.StepFrame();
            },
            warmupIterations: 6,
            measuredIterations: 30,
            label: "RichTextEditor.SteadyStateAriaV2");
    }

    // ───────────────────────────── Must-Fail Row #3 & #4 ─────────────────────────────
    [Fact]
    public async Task A2UiSurface_All18CatalogAriaV2_LiveHeadingPrecedence_KeyboardSingleActivation_And_RtlTabs()
    {
        var openedUrls = new List<Uri>();
        var opts = new A2UiSurfaceOptions
        {
            OpenUrlHandler = uri => { openedUrls.Add(uri); return true; },
        };
        A2UiCatalogRegistry catalog = new A2UiCatalogBuilder()
            .AddBasicCatalog()
            .AddCatalog(LaneCW5bGeneratedCatalog.Instance)
            .Build();
        var session = new A2UiSession(catalog: catalog, options: opts);

        byte[] payload = Encoding.UTF8.GetBytes("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "s1",
            "dataModel": {
              "form": {
                "name": "",
                "agree": false,
                "rating": 50,
                "single": "a",
                "multi": ["m1"],
                "when": "2026-12-16T09:30",
                "badgeCount": 3
              },
              "items": [{ "t": "Row 0" }, { "t": "Row 1" }]
            },
            "components": [
              { "id": "root", "component": "Column", "children": ["h1", "live_h2", "card1", "tabs1", "modal1", "vid1", "aud1", "btn_dis", "tf_inv", "cb_inv", "sl_inv", "cp_single", "cp_hidden", "cp_multi", "dt1", "list1", "badge1"] },
              { "id": "h1", "component": "Text", "variant": "h1", "text": "Main Title" },
              { "id": "live_h2", "component": "Text", "variant": "h2", "text": "Live Update", "@accessibility": { "label": "Live status", "live": "polite" } },
              { "id": "card1", "component": "Card", "child": "card_lbl" },
              { "id": "card_lbl", "component": "Text", "text": "Inside Card" },
              {
                "id": "tabs1",
                "component": "Tabs",
                "tabs": [
                  { "title": "First", "child": "t0" },
                  { "title": "Second", "child": "t1" },
                  { "title": "Third", "child": "t2" }
                ]
              },
              { "id": "t0", "component": "Text", "text": "Tab0Body" },
              { "id": "t1", "component": "Text", "text": "Tab1Body" },
              { "id": "t2", "component": "Text", "text": "Tab2Body" },
              { "id": "modal1", "component": "Modal", "title": "Confirm Action", "trigger": "modal_trig_txt", "content": "modal_body" },
              { "id": "modal_trig_txt", "component": "Text", "text": "Open Confirm" },
              { "id": "modal_body", "component": "Text", "text": "Modal Body Copy" },
              { "id": "vid1", "component": "Video", "title": "Demo Clip", "url": "https://example.com/demo.mp4" },
              { "id": "aud1", "component": "AudioPlayer", "description": "Podcast Episode", "url": "https://example.com/ep.mp3" },
              {
                "id": "btn_dis",
                "component": "Button",
                "child": "btn_dis_lbl",
                "@checks": [{ "condition": { "@call": "required", "args": { "value": { "@path": "/form/name" } } }, "message": "Name required" }]
              },
              { "id": "btn_dis_lbl", "component": "Text", "text": "Submit" },
              {
                "id": "tf_inv",
                "component": "TextField",
                "label": "Full Name",
                "value": { "@path": "/form/name" },
                "@checks": [{ "condition": { "@call": "required", "args": { "value": { "@path": "/form/name" } } }, "message": "Full name missing" }]
              },
              {
                "id": "cb_inv",
                "component": "CheckBox",
                "label": "Accept terms",
                "value": { "@path": "/form/agree" },
                "@checks": [{ "condition": { "@call": "required", "args": { "value": { "@path": "/form/name" } } }, "message": "Accept required" }]
              },
              {
                "id": "sl_inv",
                "component": "Slider",
                "label": "Rating",
                "min": 0,
                "max": 100,
                "value": { "@path": "/form/rating" },
                "@checks": [{ "condition": { "@call": "required", "args": { "value": { "@path": "/form/name" } } }, "message": "Rating check" }]
              },
              {
                "id": "cp_single",
                "component": "ChoicePicker",
                "label": "Single Option",
                "displayStyle": "chips",
                "filterable": true,
                "value": { "@path": "/form/single" },
                "options": [
                  { "label": "Alpha", "value": "a" },
                  { "label": "Echo", "value": "e" },
                  { "label": "Gamma", "value": "g" }
                ]
              },
              {
                "id": "cp_hidden",
                "component": "ChoicePicker",
                "label": "Hidden Picker",
                "@accessibility": { "hidden": true, "label": "Hidden Picker" },
                "displayStyle": "chips",
                "value": { "@path": "/form/single" },
                "options": [
                  { "label": "Hidden A", "value": "a" }
                ]
              },
              {
                "id": "cp_multi",
                "component": "ChoicePicker",
                "label": "Multi Option",
                "multipleSelection": true,
                "displayStyle": "chips",
                "value": { "@path": "/form/multi" },
                "options": [
                  { "label": "M1", "value": "m1" },
                  { "label": "M2", "value": "m2" }
                ]
              },
              {
                "id": "dt1",
                "component": "DateTimeInput",
                "label": "Departure",
                "enableDate": true,
                "enableTime": true,
                "value": { "@path": "/form/when" }
              },
              { "id": "list1", "component": "List", "maxHeight": 120, "children": { "componentId": "row_tpl", "path": "/items" } },
              { "id": "row_tpl", "component": "Text", "text": { "@path": "t" } },
              {
                "id": "badge1",
                "@catalogId": "urn:ravia:c5b-test",
                "component": "BadgeCounter",
                "label": "Alerts",
                "count": { "@path": "/form/badgeCount" }
              }
            ]
          }
        }
        """);
        Assert.True(session.IngestMessage(payload));

        var scene = new A2UiHost { Session = session, SurfaceId = "s1" };
        using RaviaTestHost<A2UiHost> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 800f, LogicalHeight = 1600f });
        _ = host.PumpAndSettle();

        AccessibilityNode[] nodes = BuildA11yNodes(host);

        // Surface root group + label.
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Agent workspace");

        // Heading h1 (Live == Off) -> Heading + HeadingLevel 1.
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.Heading && n.HeadingLevel == 1 && n.Label == "Main Title");

        // Heading h2 with Live == Polite -> Status WINS and HeadingLevel MUST be 0!
        AccessibilityNode liveNode = Assert.Single(nodes, n => n.Label == "Live status");
        Assert.Equal(AccessibilityRole.Status, liveNode.Role);
        Assert.Equal((byte)0, liveNode.HeadingLevel);
        Assert.NotEqual(AccessibilityStates.None, liveNode.States & AccessibilityStates.LivePolite);

        // Card Group + List ScrollArea.
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.ScrollArea);
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Podcast Episode");

        // Disabled Button emits Disabled state.
        AccessibilityNode disBtn = Assert.Single(nodes, n => n.Role == AccessibilityRole.Button && n.Label == "Submit");
        Assert.NotEqual(AccessibilityStates.None, disBtn.States & AccessibilityStates.Disabled);

        // Invalid TextField emits Invalid + fallback label; invalid CheckBox & Slider emit Group + Invalid; check errors emit LiveAssertive | Invalid.
        AccessibilityNode tfNode = Assert.Single(nodes, n => n.Role == AccessibilityRole.TextInput && n.Label == "Full Name");
        Assert.NotEqual(AccessibilityStates.None, tfNode.States & AccessibilityStates.Invalid);
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Accept terms" && (n.States & AccessibilityStates.Invalid) != 0);
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Rating" && (n.States & AccessibilityStates.Invalid) != 0);
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.Status && (n.States & (AccessibilityStates.LiveAssertive | AccessibilityStates.Invalid)) == (AccessibilityStates.LiveAssertive | AccessibilityStates.Invalid));

        // DateTimeInput with EnableDate && EnableTime uses distinct "Time" label (no duplicate "Departure"!).
        Assert.Single(nodes, n => n.Role == AccessibilityRole.TextInput && n.Label == "Time");

        // Tabs: Selected state on active tab 0, ArrowRight moves to tab 1, RTL mirrors ArrowRight -> tab 0!
        AccessibilityNode[] tabs = nodes.Where(n => n.Role == AccessibilityRole.Tab).ToArray();
        Assert.Equal(3, tabs.Length);
        Assert.NotEqual(AccessibilityStates.None, tabs[0].States & AccessibilityStates.Selected);
        Assert.Equal(AccessibilityStates.None, tabs[1].States & AccessibilityStates.Selected);

        Assert.True(FocusNode(host, tabs[0].ComponentId, tabs[0].StableKey));
        _ = SendKeyDown(host, KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.NotNull(await host.FindByTextAsync("Tab1Body"));

        // Enable RTL: ArrowRight now steps backward from tab 1 -> tab 0.
        scene.IsRtl = true;
        scene.TriggerRender();
        _ = host.PumpAndSettle();
        _ = SendKeyDown(host, KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.NotNull(await host.FindByTextAsync("Tab0Body"));

        scene.IsRtl = false;
        scene.TriggerRender();
        _ = host.PumpAndSettle();

        // Hidden ChoicePicker omits Group role & label on both outer root and inner option list container.
        Assert.DoesNotContain(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Hidden Picker");

        // ChoicePicker: options have AriaLabel + Checked state; single-select multi-step ArrowRight advances
        // Alpha -> Echo -> Gamma -> wrap -> Alpha, mirrors in RTL chips, and skips filtered-out options!
        AccessibilityNode alphaOpt = Assert.Single(nodes, n => n.Role == AccessibilityRole.CheckBox && n.Label == "Alpha");
        Assert.NotEqual(AccessibilityStates.None, alphaOpt.States & AccessibilityStates.Checked);
        Assert.True(FocusNode(host, alphaOpt.ComponentId, alphaOpt.StableKey));
        _ = SendKeyDown(host, KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.True(session.TryGetSurface("s1", out A2UiSurfaceState? st));
        Assert.True(st!.DataModel.TryGetValue("/form/single", out A2UiValue singleVal, out _));
        Assert.Equal("e", singleVal.StringValue);

        // Multi-step traversal without re-focusing: Echo -> Gamma -> wrap -> Alpha!
        _ = SendKeyDown(host, KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.True(st.DataModel.TryGetValue("/form/single", out singleVal, out _));
        Assert.Equal("g", singleVal.StringValue);

        _ = SendKeyDown(host, KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.True(st.DataModel.TryGetValue("/form/single", out singleVal, out _));
        Assert.Equal("a", singleVal.StringValue);

        // RTL mirroring on horizontal chips ChoicePicker: ArrowRight steps backward (Alpha -> Gamma)!
        scene.IsRtl = true;
        scene.TriggerRender();
        _ = host.PumpAndSettle();
        _ = SendKeyDown(host, KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.True(st.DataModel.TryGetValue("/form/single", out singleVal, out _));
        Assert.Equal("g", singleVal.StringValue);

        // Reset to LTR & Alpha, then apply filter "a" (matches Alpha & Gamma, hides Echo) -> ArrowRight jumps Alpha -> Gamma!
        scene.IsRtl = false;
        scene.TriggerRender();
        _ = host.PumpAndSettle();
        _ = SendKeyDown(host, KeyCode.Home);
        _ = host.PumpAndSettle();
        Assert.True(st.DataModel.TryGetValue("/form/single", out singleVal, out _));
        Assert.Equal("a", singleVal.StringValue);

        AccessibilityNode filterInput = Assert.Single(nodes, n => n.Role == AccessibilityRole.TextInput && n.Label == "Filter options");
        Assert.True(host.Controller.PerformAccessibilitySetValue(filterInput.ComponentId, filterInput.StableKey, "a"));
        _ = host.PumpAndSettle();
        AccessibilityNode[] filteredNodes = BuildA11yNodes(host);
        Assert.DoesNotContain(filteredNodes, n => n.Role == AccessibilityRole.CheckBox && n.Label == "Echo");
        AccessibilityNode filteredAlpha = Assert.Single(filteredNodes, n => n.Role == AccessibilityRole.CheckBox && n.Label == "Alpha");
        Assert.True(FocusNode(host, filteredAlpha.ComponentId, filteredAlpha.StableKey));
        _ = SendKeyDown(host, KeyCode.Right);
        _ = host.PumpAndSettle();
        Assert.True(st.DataModel.TryGetValue("/form/single", out singleVal, out _));
        Assert.Equal("g", singleVal.StringValue);

        // Clear filter so subsequent assertions see the full surface.
        Assert.True(host.Controller.PerformAccessibilitySetValue(filterInput.ComponentId, filterInput.StableKey, string.Empty));
        _ = host.PumpAndSettle();

        AccessibilityNode m2Opt = Assert.Single(nodes, n => n.Role == AccessibilityRole.CheckBox && n.Label == "M2");
        Assert.Equal(AccessibilityStates.None, m2Opt.States & AccessibilityStates.Checked);
        Assert.True(FocusNode(host, m2Opt.ComponentId, m2Opt.StableKey));
        _ = SendKeyDown(host, KeyCode.Right); // Moves focus via FocusScope (M2 -> M1), must NOT mutate multi-select!
        _ = host.PumpAndSettle();
        Assert.True(st.DataModel.TryGetValue("/form/multi", out A2UiValue multiBefore, out _));
        Assert.Equal(1, st.DataModel.GetArrayLength(multiBefore.ContainerHandle));

        _ = SendKeyDown(host, KeyCode.Space); // Single activation toggles now-focused M1 OFF once (no double-fire)!
        _ = host.PumpAndSettle();
        Assert.True(st.DataModel.TryGetValue("/form/multi", out A2UiValue multiAfterOff, out _));
        Assert.Equal(0, st.DataModel.GetArrayLength(multiAfterOff.ContainerHandle));

        Assert.True(FocusNode(host, m2Opt.ComponentId, m2Opt.StableKey));
        _ = SendKeyDown(host, KeyCode.Space); // Single activation toggles M2 ON once!
        _ = host.PumpAndSettle();
        Assert.True(st.DataModel.TryGetValue("/form/multi", out A2UiValue multiAfterOn, out _));
        Assert.Equal(1, st.DataModel.GetArrayLength(multiAfterOn.ContainerHandle));

        // AudioPlayer button: Space toggles play ONCE (no double-fire) and omits ValueUtf8.
        AccessibilityNode audioBtn = Assert.Single(nodes, n => n.Role == AccessibilityRole.Button && n.Label == "Play audio");
        Assert.Null(audioBtn.Value);
        Assert.True(FocusNode(host, audioBtn.ComponentId, audioBtn.StableKey));
        _ = SendKeyDown(host, KeyCode.Space);
        _ = host.PumpAndSettle();
        AccessibilityNode[] afterAudio = BuildA11yNodes(host);
        AccessibilityNode pauseBtn = Assert.Single(afterAudio, n => n.Role == AccessibilityRole.Button && n.Label == "Pause audio");
        Assert.NotEqual(AccessibilityStates.None, pauseBtn.States & AccessibilityStates.Selected);
        Assert.Null(pauseBtn.Value);

        // Video fallback OpenButton: Enter invokes OpenUrlHandler exactly ONCE.
        AccessibilityNode videoBtn = Assert.Single(nodes, n => n.Role == AccessibilityRole.Button && n.Label == "Demo Clip");
        Assert.True(FocusNode(host, videoBtn.ComponentId, videoBtn.StableKey));
        _ = SendKeyDown(host, KeyCode.Enter);
        _ = host.PumpAndSettle();
        Assert.Single(openedUrls);
        Assert.Equal("https://example.com/demo.mp4", openedUrls[0].AbsoluteUri);

        // Modal non-Button trigger (OpenButton with Collapsed -> Expanded), Dialog + Modal + Heading(2) + Escape close!
        AccessibilityNode modalTrig = Assert.Single(nodes, n => n.Role == AccessibilityRole.Button && (n.States & AccessibilityStates.Collapsed) != 0);
        Assert.True(FocusNode(host, modalTrig.ComponentId, modalTrig.StableKey));
        _ = SendKeyDown(host, KeyCode.Enter);
        _ = host.PumpAndSettle();
        AccessibilityNode[] modalNodes = BuildA11yNodes(host);
        AccessibilityNode dialogNode = Assert.Single(modalNodes, n => n.Role == AccessibilityRole.Dialog && n.Label == "Confirm Action");
        Assert.NotEqual(AccessibilityStates.None, dialogNode.States & AccessibilityStates.Modal);
        Assert.Contains(modalNodes, n => n.Role == AccessibilityRole.Heading && n.HeadingLevel == 2 && n.Label == "Confirm Action");

        // Escape dispatched directly on overlayKey closes modal cleanly.
        Assert.True(host.ComponentHost.TryGetComponent(new ComponentId(dialogNode.ComponentId), out RaviaComponent? surfaceComp));
        surfaceComp!.DispatchEvent(
            dialogNode.EventSlotId,
            new UiEvent(UiEventKind.KeyDown, keyCode: (ushort)KeyCode.Escape, stableKey: dialogNode.StableKey));
        _ = host.PumpAndSettle();
        Assert.DoesNotContain(BuildA11yNodes(host), n => n.Role == AccessibilityRole.Dialog);

        // Re-open modal and verify Escape from inside the modal (Close button focused) also closes cleanly.
        Assert.True(FocusNode(host, modalTrig.ComponentId, modalTrig.StableKey));
        _ = SendKeyDown(host, KeyCode.Enter);
        _ = host.PumpAndSettle();
        AccessibilityNode[] modalNodes2 = BuildA11yNodes(host);
        AccessibilityNode closeBtn = Assert.Single(modalNodes2, n => n.Role == AccessibilityRole.Button && n.Label == "Close modal");
        Assert.True(FocusNode(host, closeBtn.ComponentId, closeBtn.StableKey));
        _ = SendKeyDown(host, KeyCode.Escape);
        _ = host.PumpAndSettle();
        Assert.DoesNotContain(BuildA11yNodes(host), n => n.Role == AccessibilityRole.Dialog);

        // Source-generated [A2UiCatalogComponent] BadgeCounter 2-way binding works via Space/Click.
        AccessibilityNode badgeBtn = Assert.Single(BuildA11yNodes(host), n => n.Role == AccessibilityRole.Button && n.Label == "Alerts");
        Assert.True(FocusNode(host, badgeBtn.ComponentId, badgeBtn.StableKey));
        _ = SendKeyDown(host, KeyCode.Enter);
        _ = host.PumpAndSettle();
        Assert.True(st.DataModel.TryGetValue("/form/badgeCount", out A2UiValue cntVal, out _));
        Assert.Equal(4d, cntVal.NumberValue);

        // Zero-GC steady-state render check across all 18 catalog components + generated BadgeCounter (ForceChildRender = true)!
        scene.ForceChildRender = true;
        scene.TriggerRender();
        _ = host.PumpAndSettle();
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                scene.TriggerRender();
                _ = host.StepFrame();
            },
            warmupIterations: 6,
            measuredIterations: 30,
            label: "A2UiSurface.SteadyStateAriaV2");
    }

    // ───────────────────────────── Must-Fail Row #3 (RaviaVideoMediaAdapter) ─────────────────────────────
    [Fact]
    public void RaviaVideoMediaAdapter_EmitsGroupRoleAndAccessibleLabel()
    {
        var opts = new A2UiSurfaceOptions().UseRaviaVideo(autoPlay: false, showControls: true);
        var session = new A2UiSession(options: opts);
        Assert.True(session.IngestMessage(Encoding.UTF8.GetBytes("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "v1",
            "components": [
              { "id": "root", "component": "Video", "title": "Launch Keynote", "url": "https://example.com/keynote.mp4" }
            ]
          }
        }
        """)));

        var scene = new A2UiHost { Session = session, SurfaceId = "v1" };
        using RaviaTestHost<A2UiHost> host = RaviaTestHost.Create(scene);
        _ = host.PumpAndSettle();

        AccessibilityNode[] nodes = BuildA11yNodes(host);
        Assert.Contains(nodes, n => n.Role == AccessibilityRole.Group && n.Label == "Launch Keynote");
    }

    // ───────────────────────────── Must-Fail Row #7 (Zero Web Dependency) ─────────────────────────────
    [Fact]
    public void RichText_A2Ui_And_A2UiVideo_HaveZeroRaviaWebAssemblyReferences()
    {
        Assembly[] assemblies =
        [
            typeof(RichTextEditor).Assembly,
            typeof(A2UiSurface).Assembly,
            typeof(RaviaVideoMediaAdapter).Assembly,
        ];

        foreach (Assembly asm in assemblies)
        {
            AssemblyName[] refs = asm.GetReferencedAssemblies();
            Assert.DoesNotContain(refs, r => r.Name is not null && r.Name.StartsWith("Ravia.Web", StringComparison.Ordinal));
        }
    }
}
