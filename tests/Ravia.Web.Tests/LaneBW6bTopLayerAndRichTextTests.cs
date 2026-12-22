using Ravia.Samples.M7d.Web.Showcases;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class LaneBW6bTopLayerAndRichTextTests
{
    private sealed class TopLayerFixture : RaviaComponent, IRaviaWebRenderable
    {
        public bool PopoverOpen { get; set; } = true;
        public bool DialogOpen { get; set; } = true;
        public bool SheetOpen { get; set; } = true;
        public int PopoverCloses { get; private set; }
        public int DialogCloses { get; private set; }
        public int SheetCloses { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Text(Style.Default, "toplayer"u8, selfId.Value, 1u);
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            b.OpenElement(WebNodeKind.Col, selfId.Value, 1u, "p-4 gap-3"u8);

            b.OpenElement(WebNodeKind.Box, selfId.Value, 2u, "relative"u8);
            b.OpenElement(WebNodeKind.Button, selfId.Value, 3u, "px-3 py-2"u8);
            b.TextSpan(selfId.Value, 4u, "Trigger"u8);
            b.CloseElement();
            b.OpenOverlay(
                WebNodeKind.Popover,
                selfId.Value,
                10u,
                "p-3 rounded-lg"u8,
                OverlayPlacement.BottomStart,
                offsetPx: 6,
                isOpen: PopoverOpen,
                isTooltip: false,
                eventSlotId: 1,
                closeOnOutsideClick: true,
                trapFocus: false,
                ariaLabel: "Menu popover",
                testId: "tl-popover");
            if (PopoverOpen)
            {
                b.Text(selfId.Value, 11u, "text-sm"u8, "Popover body"u8);
            }

            b.CloseOverlay();
            b.CloseElement();

            if (DialogOpen)
            {
                b.OpenDialog(
                    selfId.Value,
                    20u,
                    "p-6 rounded-xl"u8,
                    isOpen: true,
                    isModal: true,
                    closeOnOutsideClick: true,
                    trapFocus: true,
                    eventSlotId: 2,
                    ariaLabel: "Confirm dialog",
                    testId: "tl-dialog");
                b.Text(selfId.Value, 21u, "text-base"u8, "Dialog body"u8);
                b.CloseDialog();
            }

            if (SheetOpen)
            {
                b.OpenBottomSheet(
                    selfId.Value,
                    30u,
                    "p-4 rounded-t-xl"u8,
                    isOpen: true,
                    isModal: true,
                    closeOnOutsideClick: true,
                    trapFocus: true,
                    eventSlotId: 3,
                    ariaLabel: "Actions sheet",
                    testId: "tl-sheet");
                b.Text(selfId.Value, 31u, "text-sm"u8, "Sheet body"u8);
                b.CloseBottomSheet();
            }

            b.CloseElement();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (e.Kind != UiEventKind.Close)
            {
                return;
            }

            switch (slotId)
            {
                case 1:
                    PopoverCloses++;
                    PopoverOpen = false;
                    StateHasChanged();
                    break;
                case 2:
                    DialogCloses++;
                    DialogOpen = false;
                    StateHasChanged();
                    break;
                case 3:
                    SheetCloses++;
                    SheetOpen = false;
                    StateHasChanged();
                    break;
            }
        }
    }

    private sealed class NativeRichTextComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default, selfId.Value, 1u);
            b.BeginRichText(Style.Default, default, selfId.Value, 2u, InteractionFlags.Clickable, eventSlotId: 5);
            b.AddRichTextSpan("Intro.\nLine 2 "u8);
            var linkSpan = new RichTextSpan
            {
                Color = ColorToken.FromRgba(59, 130, 246, 255),
                FontSize = 15f,
                FontWeight = 700,
                Flags = RichTextSpanFlags.Underline,
                LinkId = 42,
            };
            b.AddRichTextSpan("Docs"u8, in linkSpan);
            b.EndRichText();
            b.CloseCol();
        }
    }

    private sealed class TestBackHandler : IBackHandler
    {
        public bool Handled { get; private set; }
        public bool CanHandleBack => true;
        public bool HandlesEscape => true;
        public bool HandleBack()
        {
            Handled = true;
            return true;
        }
    }

    [Fact]
    public void TopLayer_PopoverDialogBottomSheet_OpenDismissAndFocusContract()
    {
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var fixture = new TopLayerFixture();

        ComponentId rootId = host.MountRoot(fixture, "#app");
        host.RenderFrame();

        Assert.True(backend.SyncOverlayCount >= 3);
        string html = backend.RenderHtmlSnapshot();

        Assert.Contains("data-testid=\"tl-popover\"", html, StringComparison.Ordinal);
        Assert.Contains("popover=\"auto\"", html, StringComparison.Ordinal);
        Assert.Contains("<dialog", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"tl-dialog\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-modal=\"true\"", html, StringComparison.Ordinal);
        Assert.Contains("ravia-bottom-sheet", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"tl-sheet\"", html, StringComparison.Ordinal);

        Assert.True(backend.TryFindNodeByTestId("tl-popover", out uint popComp, out uint popKey, out ushort popSlot));
        Assert.True(backend.TryFindNodeByTestId("tl-dialog", out uint dlgComp, out uint dlgKey, out ushort dlgSlot));
        Assert.True(backend.TryFindNodeByTestId("tl-sheet", out uint shComp, out uint shKey, out ushort shSlot));

        // Dismiss all 3 overlays via DispatchOverlayClose -> UiEventKind.Close.
        Assert.True(host.DispatchOverlayClose(popComp, popKey, popSlot));
        Assert.True(host.DispatchOverlayClose(dlgComp, dlgKey, dlgSlot));
        Assert.True(host.DispatchOverlayClose(shComp, shKey, shSlot));
        Assert.Equal(1, fixture.PopoverCloses);
        Assert.Equal(1, fixture.DialogCloses);
        Assert.Equal(1, fixture.SheetCloses);

        host.RenderFrame();
        string afterHtml = backend.RenderHtmlSnapshot();
        Assert.DoesNotContain("data-testid=\"tl-dialog\"", afterHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-testid=\"tl-sheet\"", afterHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("Popover body", afterHtml, StringComparison.Ordinal);

        // Fallback to TryHandleBack when eventSlotId == 0.
        var backHandler = new TestBackHandler();
        host.Components.RegisterBackHandler(rootId, backHandler);
        Assert.True(host.DispatchOverlayClose(popComp, popKey, eventSlotId: 0));
        Assert.True(backHandler.Handled);
    }

    [Fact]
    public void RichText_MultiSpanClickableAndSelectionArea_DomParity()
    {
        // Part A: Compiled .ravia <RichText> with styled <Span>, clickable <Span OnClick>, <br/>, @if, and <SelectionArea>/<SelectionOptOut>.
        var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);
        var showcase = new WebDomParityShowcase();

        host.MountRoot(showcase, "#app");
        host.RenderFrame();

        string html = backend.RenderHtmlSnapshot();
        Assert.Contains("data-testid=\"b6b-selection\"", html, StringComparison.Ordinal);
        Assert.Contains("select-text", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"b6b-optout\"", html, StringComparison.Ordinal);
        Assert.Contains("select-none", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"b6b-richtext\"", html, StringComparison.Ordinal);
        Assert.Contains("<p ", html, StringComparison.Ordinal);
        Assert.Contains("<br />", html, StringComparison.Ordinal);
        Assert.Contains("role=\"link\"", html, StringComparison.Ordinal);
        Assert.Contains("tabindex=\"0\"", html, StringComparison.Ordinal);
        Assert.Contains("release notes", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Notes opened", html, StringComparison.Ordinal);

        // Find the clickable <Span OnClick> by role="link" and dispatch Click.
        Assert.True(backend.TryFindNodeByRole("link", out uint spanComp, out uint spanKey, out ushort spanSlot));
        Assert.NotEqual((ushort)0, spanSlot);
        Assert.True(host.DispatchWebEvent(new WebInputEvent(spanComp, spanKey, spanSlot, UiEventKind.Click)));
        Assert.Equal(1, showcase.SpanClicks);

        host.RenderFrame();
        Assert.Contains("Notes opened", backend.RenderHtmlSnapshot(), StringComparison.Ordinal);

        // Part B: FrameArena Tier-3 translation of native ElementKind.RichText (ActiveRichTextSpans + LinkId).
        var nativeBackend = new InMemoryWebDomBackend();
        using var nativeHost = new RaviaWebHost(nativeBackend);
        var nativeRt = new NativeRichTextComponent();
        nativeHost.MountRoot(nativeRt, "#app");
        nativeHost.RenderFrame();

        string nativeHtml = nativeBackend.RenderHtmlSnapshot();
        Assert.Contains("ravia-richtext", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("Intro.", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("<br />", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("Line 2 ", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("Docs", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("role=\"link\"", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("tabindex=\"0\"", nativeHtml, StringComparison.Ordinal);
        Assert.Contains("text-decoration:underline;", nativeHtml, StringComparison.Ordinal);
    }
}
