using Ravia.Web;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Learn snippets for Lane B (<c>B6b</c>): live browser viewport &amp; media preference sync,
/// sticky manual theme override, Top-Layer dialogs, windowed DOM <c>&lt;Virtualize&gt;</c>, and WAI-ARIA v2 setters.
/// </summary>
public static class LaneBW6bSnippets
{
    public sealed class ParityDemoComponent : RaviaComponent, IRaviaWebRenderable
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenBox(Style.Default, selfId.Value, 1u);
            b.CloseBox();
        }

        public void RenderWeb(scoped ref WebTreeBuilder b, ComponentId selfId)
        {
            int dialogNode = b.OpenDialog(selfId.Value, 10u, "ravia-dialog"u8, isOpen: true, isModal: true, closeOnOutsideClick: true, ariaLabel: "Confirm");
            b.SetNodeSemantics(dialogNode, AccessibilityRole.Dialog, AccessibilityStates.Modal);
            b.Text(selfId.Value, 11u, ReadOnlySpan<byte>.Empty, "Delete item?"u8);
            b.CloseDialog();

            int sliderNode = b.OpenElement(WebNodeKind.Box, selfId.Value, 20u, ReadOnlySpan<byte>.Empty);
            b.SetNodeSemantics(sliderNode, AccessibilityRole.Slider, AccessibilityStates.None, valueUtf8: "50%"u8, tabIndex: 0);
            b.SetNodeAriaRange(sliderNode, valueMin: 0f, valueMax: 100f, valueNow: 50f);
            b.SetNodeAriaExtras(sliderNode, orientation: 1, hasPopupUtf8: ReadOnlySpan<byte>.Empty, controlsUtf8: "vol-out"u8);
            b.CloseElement();

            _ = b.OpenScrollView(selfId.Value, 30u, "h-[240px] overflow-y-auto flex flex-col gap-1"u8, gapRow: 4f, initialViewportHeight: 240f);
            VirtualizeWindow window = b.BeginVirtualize(selfId.Value, 31u, itemCount: 10_000, estimatedItemSize: 36f, overscan: 3);
            for (int i = window.StartIndex; i < window.EndIndex; i++)
            {
                b.BeginVirtualizeItem(window.SlotIndex, i, window.Orientation);
                b.Text(selfId.Value, RaviaKeys.Combine(32u, (uint)i), ReadOnlySpan<byte>.Empty, $"Row #{i}");
                b.EndVirtualizeItem();
            }

            b.EndVirtualize(in window);
            b.CloseScrollView();
        }
    }

    public static string RunViewportMediaAndScrollParity()
    {
        using var backend = new InMemoryWebDomBackend();
        using var host = new RaviaWebHost(backend);

        // Pre-mount viewport & media preferences prevent cold-load theme/breakpoint flash.
        host.UpdateViewport(480f, 800f, dpiScale: 2f, InputModality.Touch);
        host.UpdateMediaPreferences(new AccessibilityPreferences(
            prefersReducedMotion: true,
            prefersHighContrast: true,
            systemColorScheme: SystemColorScheme.Light));

        ComponentId rootId = host.MountRoot<ParityDemoComponent>();

        // Explicit manual theme override persists until ResetThemeToSystem().
        host.SetDarkTheme(true);
        host.UpdateMediaPreferences(new AccessibilityPreferences(systemColorScheme: SystemColorScheme.Light));
        host.ResetThemeToSystem();
        host.SetThemeFollowMode(ThemeFollowMode.System);

        // Synchronize browser scroll metrics into ScrollStateTable / VirtualizeStateTable.
        host.DispatchScrollSync(rootId.Value, 30u, 0f, 3600f, 480f, 240f, 480f, 399_996f);
        _ = host.RenderFrame();
        return backend.RenderHtmlSnapshot();
    }
}
