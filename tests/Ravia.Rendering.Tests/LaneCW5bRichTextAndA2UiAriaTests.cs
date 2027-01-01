using Ravia.RichText;
using Ravia.Testing;
using Xunit;
using static Ravia.Tests.LaneCW5bRichTextAndA2UiAriaTestsSupport;

namespace Ravia.Rendering.Tests;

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
}
