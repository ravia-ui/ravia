using System.Text;
using Ravia.A2Ui;
using Ravia.A2Ui.Video;
using Ravia.RichText;
using Ravia.Samples.M7d.Web.Showcases;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Wave 5C Slice C5b (<c>M12c.2</c>) HTML (<see cref="RaviaWebHost"/>) and WebGPU (<see cref="RaviaWebGpuHost"/>)
/// parity tests for <see cref="RichTextEditor"/>, <see cref="A2UiSurface"/>, <see cref="RaviaVideoMediaAdapter"/>,
/// and <see cref="WebRichTextA2UiShowcase"/> (Must-Fail Rows #1–#6).
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneCW5bWebRichTextA2UiShowcaseTests
{
    private sealed class RichEditorWebHostFixture : RaviaComponent
    {
        public RichDocument Document { get; set; } = RichDocumentHtmlCodec.FromHtml(
            "<h1>Heading 1</h1><h2>Heading 2</h2><p>Hello world</p><ol><li>First item</li></ol>");
        public bool ReadOnly { get; set; }
        public RichTextEditor? Editor { get; private set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out RichTextEditor? editor, out ComponentId childId))
            {
                editor = new RichTextEditor
                {
                    Document = Document,
                    ToolbarMode = RichTextToolbarMode.Standard,
                    AriaLabel = "Web rich editor",
                    TestId = "web-rt-root",
                };
                childId = b.MountChild(selfId, 1u, 1u, editor);
                Editor = editor;
            }

            bool changed = !ReferenceEquals(editor.Document, Document) || editor.ReadOnly != ReadOnly;
            if (changed)
            {
                editor.Document = Document;
                editor.ReadOnly = ReadOnly;
            }

            b.RenderChild(editor, childId, paramsChanged: changed, forceRender: true);
        }
    }

    private sealed class A2UiWebHostFixture : RaviaComponent
    {
        public A2UiSession Session { get; set; } = null!;
        public string SurfaceId { get; set; } = "w1";

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 1u, out A2UiSurface? surface, out ComponentId childId))
            {
                surface = new A2UiSurface
                {
                    Session = Session,
                    SurfaceId = SurfaceId,
                    AriaLabel = "Web A2UI surface",
                    TestId = "web-a2ui-root",
                };
                childId = b.MountChild(selfId, 1u, 1u, surface);
            }

            b.RenderChild(surface, childId, paramsChanged: false);
        }
    }

    // ───────────────────────────── Must-Fail Row #1 & #2 (HTML + WebGPU RichTextEditor) ─────────────────────────────
    [Fact]
    public void RichTextEditor_HtmlDomAria_Shortcuts_LinkBar_And_ZeroGcDirtyFrames()
    {
        var fixture = new RichEditorWebHostFixture();
        fixture.Document.Selection = new RichDocumentSelection(new RichDocumentPosition(2, 0), new RichDocumentPosition(2, 5));

        using var domBackend = new InMemoryWebDomBackend();
        using var webHost = new RaviaWebHost(domBackend);
        webHost.MountRoot(fixture);

        string html = domBackend.RenderHtmlSnapshot();

        // Root surface: role="group", aria-label, data-testid; editable body: role="textbox", NO invalid aria-valuetext!
        Assert.True(domBackend.TryFindNodeByTestId("web-rt-root", out uint rtComp, out uint rtKey, out ushort rtSlot));
        Assert.True(domBackend.TryGetNodeAttribute(rtComp, rtKey, "role", out string rtRole));
        Assert.Equal("group", rtRole);
        Assert.Contains("aria-label=\"Web rich editor\"", html, StringComparison.Ordinal);
        Assert.False(domBackend.TryGetNodeAttribute(rtComp, rtKey, "aria-valuetext", out string unusedRtVal));
        Assert.Empty(unusedRtVal);
        Assert.Contains("role=\"textbox\"", html, StringComparison.Ordinal);

        // Toolbar group + semantic <button>s with descriptive aria-label, NO tabindex="-1" on toolbar, NO aria-valuetext on buttons!
        Assert.Contains("role=\"group\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Formatting toolbar\"", html, StringComparison.Ordinal);
        Assert.False(domBackend.TryGetNodeAttribute(rtComp, RichTextEditor.ToolbarKey, "tabindex", out string tbTabIndex));
        Assert.Empty(tbTabIndex);
        Assert.Contains("<button", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Bold\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Undo\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-disabled=\"true\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-valuetext=\"Active\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-valuetext=\"Inactive\"", html, StringComparison.Ordinal);

        // Headings project role="heading" + aria-level="1"/"2".
        Assert.Contains("role=\"heading\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-level=\"1\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-level=\"2\"", html, StringComparison.Ordinal);

        // Direct KeyDown Cmd+B on EditorBodyKey (role="textbox") toggles Bold and emits aria-selected="true" on Bold <button>.
        Assert.True(fixture.Editor!.AcceptsTextInput(RichTextEditor.EditorBodyKey));
        Assert.True(webHost.DispatchWebEvent(new WebInputEvent(
            rtComp,
            RichTextEditor.EditorBodyKey,
            RichTextEditor.EventSlotEditorSurface,
            UiEventKind.KeyDown,
            keyCode: (ushort)KeyCode.B,
            modifiers: (byte)KeyModifiers.Meta)));
        _ = webHost.RenderFrame();
        Assert.True(fixture.Document.HasMark(RichInlineMarks.Bold, fixture.Document.Selection));
        Assert.Contains("aria-selected=\"true\"", domBackend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // Cmd+K opens Link URL bar; Cmd+B while open is suspended; LinkInput accepts DispatchTextInputEvent + Enter submit!
        Assert.True(webHost.DispatchWebEvent(new WebInputEvent(
            rtComp,
            rtKey,
            rtSlot,
            UiEventKind.KeyDown,
            keyCode: (ushort)KeyCode.K,
            modifiers: (byte)KeyModifiers.Meta)));
        _ = webHost.RenderFrame();
        Assert.True(fixture.Editor!.IsLinkEditorOpen);
        Assert.Contains("aria-label=\"Edit link\"", domBackend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        _ = webHost.DispatchWebEvent(new WebInputEvent(
            rtComp,
            rtKey,
            rtSlot,
            UiEventKind.KeyDown,
            keyCode: (ushort)KeyCode.B,
            modifiers: (byte)KeyModifiers.Meta));
        Assert.True(fixture.Document.HasMark(RichInlineMarks.Bold, fixture.Document.Selection));

        Assert.True(webHost.DispatchTextInputEvent(
            rtComp,
            RichTextEditor.LinkInputKey,
            RichTextEditor.EventSlotLinkInput,
            "https://ravia.dev/docs",
            UiEventKind.Input));
        Assert.True(webHost.DispatchTextInputEvent(
            rtComp,
            RichTextEditor.LinkInputKey,
            RichTextEditor.EventSlotLinkInput,
            "https://ravia.dev/docs",
            UiEventKind.Submit));
        _ = webHost.RenderFrame();
        Assert.False(fixture.Editor.IsLinkEditorOpen);
        Assert.Equal("https://ravia.dev/docs", fixture.Document.GetCommonLinkUrl(fixture.Document.Selection));

        // Cmd+Z undoes link cleanly.
        Assert.True(webHost.DispatchWebEvent(new WebInputEvent(
            rtComp,
            rtKey,
            rtSlot,
            UiEventKind.KeyDown,
            keyCode: (ushort)KeyCode.Z,
            modifiers: (byte)KeyModifiers.Meta)));
        _ = webHost.RenderFrame();
        Assert.Null(fixture.Document.GetCommonLinkUrl(fixture.Document.Selection));

        // ReadOnly mode switches body from role="textbox" to role="group" on HTML DOM (zero role="textbox").
        fixture.ReadOnly = true;
        fixture.TriggerRender();
        _ = webHost.RenderFrame();
        string roHtml = domBackend.RenderHtmlSnapshot();
        Assert.DoesNotContain("role=\"textbox\"", roHtml, StringComparison.Ordinal);
        Assert.True(domBackend.TryGetNodeAttribute(rtComp, RichTextEditor.EditorBodyKey, "role", out string roBodyRole));
        Assert.Equal("group", roBodyRole);

        fixture.ReadOnly = false;
        fixture.TriggerRender();
        _ = webHost.RenderFrame();

        // 0 B steady-state managed GC on dirty RichTextEditor frames under RaviaWebHost (incl. NumberedListItem)!
        for (int i = 0; i < 6; i++)
        {
            fixture.TriggerRender();
            _ = webHost.RenderFrame();
        }

        long beforeHtml = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            fixture.TriggerRender();
            _ = webHost.RenderFrame();
        }

        long htmlDelta = GC.GetAllocatedBytesForCurrentThread() - beforeHtml;
        Assert.Equal(0L, htmlDelta);

        // Idle demand == false & 0 patches.
        Assert.False(webHost.NeedsFrame);
        Assert.Equal(0, webHost.RenderFrame());
    }

    [Fact]
    public async Task RichTextEditor_WebGpuImeProxy_Typing_CjkCommit_Shortcuts_And_ZeroGc()
    {
        var fixture = new RichEditorWebHostFixture();
        fixture.Document.Selection = RichDocumentSelection.Collapsed(2, fixture.Document.GetBlock(2).LengthBytes);

        using var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend);
        Assert.True(await gpuHost.InitializeAsync("c5b-rt-gpu", 960f, 720f, 1f));
        gpuHost.MountRoot(fixture);
        _ = gpuHost.RenderFrame();

        // Click into editor body to focus EditorSurfaceKey -> hidden browser IME proxy activates!
        float clickX = 120f;
        float clickY = 120f;
        ReadOnlySpan<ElementNode> gpuNodes = gpuHost.Arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> gpuBoxes = gpuHost.Arena.ActiveLayoutBoxes;
        for (int i = 0; i < gpuNodes.Length && i < gpuBoxes.Length; i++)
        {
            if (gpuNodes[i].StableKey == RichTextEditor.EditorBodyKey && gpuBoxes[i].Width > 1f && gpuBoxes[i].Height > 1f)
            {
                clickX = gpuBoxes[i].X + (gpuBoxes[i].Width * 0.5f);
                clickY = gpuBoxes[i].Y + (gpuBoxes[i].Height * 0.5f);
                break;
            }
        }

        _ = gpuHost.DispatchPointerDown(clickX, clickY);
        _ = gpuHost.DispatchPointerUp(clickX, clickY);
        _ = gpuHost.RenderFrame();
        Assert.True(gpuHost.GetImeOverlayState().IsVisible);

        // Printable UTF-8 typing + CJK IME commit flow straight into RichDocument.
        Assert.True(gpuHost.DispatchTextInput("!"u8));
        Assert.True(gpuHost.DispatchImeCommitText("世界"u8));
        _ = gpuHost.RenderFrame();

        string plain = fixture.Document.ToPlainText();
        Assert.Contains("!", plain, StringComparison.Ordinal);
        Assert.Contains("世界", plain, StringComparison.Ordinal);

        // Cmd+A + Cmd+B toggles Bold once (no double-fire under ShortcutScope + HandleEditorKeyDown).
        _ = gpuHost.DispatchKeyDown(KeyCode.A, KeyModifiers.Meta);
        _ = gpuHost.DispatchKeyDown(KeyCode.B, KeyModifiers.Meta);
        _ = gpuHost.RenderFrame();
        Assert.True(fixture.Document.HasMark(RichInlineMarks.Bold, fixture.Document.Selection));

        // 0 B steady-state GC on RaviaWebGpuHost across 30 dirty frames + 0 idle demands.
        for (int i = 0; i < 6; i++)
        {
            fixture.TriggerRender();
            _ = gpuHost.RenderFrame();
        }

        long beforeGpu = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            fixture.TriggerRender();
            _ = gpuHost.RenderFrame();
        }

        long gpuDelta = GC.GetAllocatedBytesForCurrentThread() - beforeGpu;
        Assert.Equal(0L, gpuDelta);
        Assert.False(gpuHost.NeedsFrame);
        Assert.False(gpuHost.RenderFrame());
    }

    // ───────────────────────────── Must-Fail Row #3 & #4 (HTML A2UiSurface ARIA) ─────────────────────────────
    [Fact]
    public void A2UiSurface_HtmlDomProjects_Checked_Selected_DialogModal_Heading_LiveStatus_Invalid()
    {
        var session = new A2UiSession();
        Assert.True(session.IngestMessage(Encoding.UTF8.GetBytes("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "w1",
            "dataModel": { "choice": "opt1", "name": "" },
            "components": [
              { "id": "root", "component": "Column", "children": ["h1", "live_h2", "tabs", "cp", "tf", "modal"] },
              { "id": "h1", "component": "Text", "variant": "h1", "text": "Title" },
              { "id": "live_h2", "component": "Text", "variant": "h2", "text": "Notice", "@accessibility": { "label": "Status banner", "live": "assertive" } },
              { "id": "tabs", "component": "Tabs", "tabs": [{ "title": "A", "child": "ta" }, { "title": "B", "child": "tb" }] },
              { "id": "ta", "component": "Text", "text": "Panel A" },
              { "id": "tb", "component": "Text", "text": "Panel B" },
              {
                "id": "cp",
                "component": "ChoicePicker",
                "label": "Mode",
                "displayStyle": "chips",
                "value": { "@path": "/choice" },
                "options": [
                  { "label": "Option One", "value": "opt1" },
                  { "label": "Option Two", "value": "opt2" }
                ]
              },
              {
                "id": "tf",
                "component": "TextField",
                "label": "Username",
                "value": { "@path": "/name" },
                "@checks": [{ "condition": { "@call": "required", "args": { "value": { "@path": "/name" } } }, "message": "Required" }]
              },
              { "id": "modal", "component": "Modal", "title": "Settings Dialog", "trigger": "m_btn", "content": "m_body" },
              { "id": "m_btn", "component": "Button", "child": "m_btn_lbl" },
              { "id": "m_btn_lbl", "component": "Text", "text": "Open" },
              { "id": "m_body", "component": "Text", "text": "Dialog body" }
            ]
          }
        }
        """)));

        var fixture = new A2UiWebHostFixture { Session = session, SurfaceId = "w1" };
        using var domBackend = new InMemoryWebDomBackend();
        using var webHost = new RaviaWebHost(domBackend);
        webHost.MountRoot(fixture);

        string html = domBackend.RenderHtmlSnapshot();

        // Surface root testId + aria-label + role="group".
        Assert.True(domBackend.TryFindNodeByTestId("web-a2ui-root", out uint sComp, out uint sKey, out _));
        Assert.True(domBackend.TryGetNodeAttribute(sComp, sKey, "role", out string sRole));
        Assert.Equal("group", sRole);
        Assert.Contains("aria-label=\"Web A2UI surface\"", html, StringComparison.Ordinal);

        // h1 -> heading + aria-level="1"; live_h2 -> status + aria-live="assertive" + NO aria-level!
        Assert.True(domBackend.TryFindNodeByTestId("h1", out uint h1Comp, out uint h1Key, out _));
        Assert.True(domBackend.TryGetNodeAttribute(h1Comp, h1Key, "role", out string h1Role));
        Assert.Equal("heading", h1Role);
        Assert.True(domBackend.TryGetNodeAttribute(h1Comp, h1Key, "aria-level", out string h1Level));
        Assert.Equal("1", h1Level);

        Assert.True(domBackend.TryFindNodeByTestId("live_h2", out uint liveComp, out uint liveKey, out _));
        Assert.True(domBackend.TryGetNodeAttribute(liveComp, liveKey, "role", out string liveRole));
        Assert.Equal("status", liveRole);
        Assert.True(domBackend.TryGetNodeAttribute(liveComp, liveKey, "aria-live", out string liveAttr));
        Assert.Equal("assertive", liveAttr);
        Assert.False(domBackend.TryGetNodeAttribute(liveComp, liveKey, "aria-level", out string unusedLevel));
        Assert.Empty(unusedLevel);

        // Tabs aria-selected="true" & ChoicePicker aria-checked="true" + option aria-label!
        Assert.Contains("role=\"tablist\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-selected=\"true\"", html, StringComparison.Ordinal);
        Assert.Contains("role=\"checkbox\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-checked=\"true\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Option One\"", html, StringComparison.Ordinal);

        // Invalid TextField projects aria-invalid="true".
        Assert.True(domBackend.TryFindNodeByTestId("tf", out uint tfComp, out uint tfKey, out _));
        Assert.True(domBackend.TryGetNodeAttribute(tfComp, tfKey, "aria-invalid", out string tfInv));
        Assert.Equal("true", tfInv);

        // Modal trigger button starts aria-expanded="false"; clicking opens <dialog aria-modal="true" aria-label="Settings Dialog">!
        Assert.True(domBackend.TryFindNodeByTestId("m_btn", out uint mbComp, out uint mbKey, out ushort mbSlot));
        Assert.True(domBackend.TryGetNodeAttribute(mbComp, mbKey, "aria-expanded", out string exp0));
        Assert.Equal("false", exp0);

        Assert.True(webHost.DispatchWebEvent(new WebInputEvent(mbComp, mbKey, mbSlot, UiEventKind.Click)));
        _ = webHost.RenderFrame();
        string openHtml = domBackend.RenderHtmlSnapshot();
        Assert.Contains("<dialog", openHtml, StringComparison.Ordinal);
        Assert.Contains("aria-modal=\"true\"", openHtml, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Settings Dialog\"", openHtml, StringComparison.Ordinal);
        Assert.True(domBackend.TryGetNodeAttribute(mbComp, mbKey, "aria-expanded", out string exp1));
        Assert.Equal("true", exp1);
    }

    // ───────────────────────────── Must-Fail Row #5 & #6 (Unified Showcase HTML + WebGPU) ─────────────────────────────
    [Fact]
    public async Task WebRichTextA2UiShowcase_RunsIdenticallyOnHtmlAndWebGpu_WithZeroIdleAndZeroGpuGc()
    {
        // 1. Semantic HTML host
        var htmlShowcase = new WebRichTextA2UiShowcase();
        using var domBackend = new InMemoryWebDomBackend();
        using var webHost = new RaviaWebHost(domBackend);
        webHost.MountRoot(htmlShowcase);

        string htmlSnap = domBackend.RenderHtmlSnapshot();
        Assert.Contains("data-testid=\"c5b-rich-editor\"", htmlSnap, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"c5b-a2ui-surface\"", htmlSnap, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"c5b-datagrid\"", htmlSnap, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"c5b-status-meter\"", htmlSnap, StringComparison.Ordinal);
        Assert.Contains("role=\"table\"", htmlSnap, StringComparison.Ordinal);
        Assert.Contains("role=\"progressbar\"", htmlSnap, StringComparison.Ordinal);

        // Export HTML & Markdown + ReadOnly toggle + Stream A2UI update + custom StatusMeter bump + Publish userAction.
        htmlShowcase.ExportHtml();
        _ = webHost.RenderFrame();
        Assert.Contains("<h1>Ravia Web Release Notes</h1>", htmlShowcase.ExportPreview, StringComparison.Ordinal);
        Assert.Contains("<ol><li>Direct WebGPU single-pass rendering</li></ol>", htmlShowcase.ExportPreview, StringComparison.Ordinal);

        htmlShowcase.ExportMarkdown();
        _ = webHost.RenderFrame();
        Assert.Contains("# Ravia Web Release Notes", htmlShowcase.ExportPreview, StringComparison.Ordinal);

        htmlShowcase.StreamDataUpdate();
        _ = webHost.RenderFrame();
        Assert.True(htmlShowcase.A2UiSession.TryGetSurface(WebRichTextA2UiShowcase.DemoSurfaceId, out A2UiSurfaceState? htmlState));
        Assert.True(htmlState!.DataModel.TryGetValue("/release/score", out A2UiValue streamedScore, out _));
        Assert.Equal(80d, streamedScore.NumberValue);

        // Click custom @catalogId StatusMeter "+10" button -> 2-way updates /release/score to 90.
        Assert.True(domBackend.TryFindNodeByTestId("c5b-status-meter-bump", out uint bumpComp, out uint bumpKey, out ushort bumpSlot));
        Assert.True(webHost.DispatchWebEvent(new WebInputEvent(bumpComp, bumpKey, bumpSlot, UiEventKind.Click)));
        _ = webHost.RenderFrame();
        Assert.True(htmlState.DataModel.TryGetValue("/release/score", out A2UiValue bumpedScore, out _));
        Assert.Equal(90d, bumpedScore.NumberValue);

        // Click Publish Release button -> logs outgoing userAction.
        Assert.True(domBackend.TryFindNodeByTestId("btn_publish", out uint pubComp, out uint pubKey, out ushort pubSlot));
        Assert.True(webHost.DispatchWebEvent(new WebInputEvent(pubComp, pubKey, pubSlot, UiEventKind.Click)));
        _ = webHost.RenderFrame();
        Assert.Contains("publish_release", htmlShowcase.LastActionLog, StringComparison.Ordinal);

        // HTML idle demand == false and 0 B idle GC.
        Assert.False(webHost.NeedsFrame);
        int idlePatches = 0;
        long beforeHtmlIdle = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            idlePatches += webHost.RenderFrame();
        }

        long htmlIdleDelta = GC.GetAllocatedBytesForCurrentThread() - beforeHtmlIdle;
        Assert.Equal(0, idlePatches);
        Assert.Equal(0L, htmlIdleDelta);

        // 2. Direct WebGPU host (identical showcase!)
        var gpuShowcase = new WebRichTextA2UiShowcase();
        using var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend);
        Assert.True(await gpuHost.InitializeAsync("c5b-showcase-gpu", 1024f, 900f, 1f));
        gpuHost.MountRoot(gpuShowcase);
        _ = gpuHost.RenderFrame();
        Assert.True(gpuHost.Arena.NodeCount > 20);

        gpuShowcase.StreamDataUpdate();
        _ = gpuHost.RenderFrame();
        Assert.True(gpuShowcase.A2UiSession.TryGetSurface(WebRichTextA2UiShowcase.DemoSurfaceId, out A2UiSurfaceState? gpuState));
        Assert.True(gpuState!.DataModel.TryGetValue("/release/score", out A2UiValue gpuScore, out _));
        Assert.Equal(80d, gpuScore.NumberValue);

        // Collect ALL mounted ComponentIds (root showcase, RichTextEditor, A2UiSurface, StatusMeterWidget, DataGrid,
        // and delegated A2UI controls) so every frame forces real child re-renders bypassing ComponentHost memoization!
        var mountedIdSet = new HashSet<uint> { gpuHost.Components.RootId.Value };
        ReadOnlySpan<ElementNode> showcaseNodes = gpuHost.Arena.ActiveNodes;
        for (int i = 0; i < showcaseNodes.Length; i++)
        {
            if (showcaseNodes[i].ComponentId != 0u)
            {
                _ = mountedIdSet.Add(showcaseNodes[i].ComponentId);
            }
        }

        uint[] mountedIds = mountedIdSet.ToArray();
        Assert.True(mountedIds.Length >= 5);

        // Warm up & verify 0 B steady-state managed GC across 30 full dirty frames on RaviaWebGpuHost!
        for (int i = 0; i < 6; i++)
        {
            for (int c = 0; c < mountedIds.Length; c++)
            {
                gpuHost.Components.MarkComponentDirty(new ComponentId(mountedIds[c]));
            }

            _ = gpuHost.RenderFrame();
        }

        long beforeGpu = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 30; i++)
        {
            for (int c = 0; c < mountedIds.Length; c++)
            {
                gpuHost.Components.MarkComponentDirty(new ComponentId(mountedIds[c]));
            }

            _ = gpuHost.RenderFrame();
        }

        long gpuDelta = GC.GetAllocatedBytesForCurrentThread() - beforeGpu;
        Assert.Equal(0L, gpuDelta);

        // WebGPU idle demand == false and 0 GPU frames submitted.
        Assert.False(gpuHost.NeedsFrame);
        Assert.False(gpuHost.RenderFrame());
    }
}
