using Ravia.Gpu;
using Ravia.Host;
using Ravia.RichText;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneDW1MobileImeAndBridgeTests</c> cases, used by more than one suite.</summary>
internal static class LaneDW1MobileImeAndBridgeTestsSupport
{
    internal static void Click(FrameLoopController controller, float x, float y)
    {
        var down = new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary);
        var up = new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary);
        _ = controller.HandlePointerEvent(in down);
        _ = controller.HandlePointerEvent(in up);
    }

    internal static LayoutBox FindNodeBox(FrameArena arena, uint componentId, uint stableKey)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == componentId && nodes[i].StableKey == stableKey)
            {
                return boxes[i];
            }
        }

        throw new InvalidOperationException($"Node ({componentId}, 0x{stableKey:X}) not found in FrameArena.");
    }

    internal sealed class MobileRichEditorRoot(RichDocument document) : RaviaComponent
    {
        public bool SubmitOnEnter { get; set; }
        public RichTextEditor? Editor { get; private set; }
        public ComponentId EditorId { get; private set; }
        public int SubmitCount { get; private set; }

        public void ForceDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(12f),
            };
            _ = b.OpenCol(in rootStyle, selfId.Value, 1u);
            if (!b.TryGetChild(selfId, 2u, 0u, out RichTextEditor? editor, out ComponentId editorId))
            {
                editor = new RichTextEditor
                {
                    Document = document,
                    Placeholder = "Tap to compose...",
                    OnSubmit = new RaviaCallback(this, static owner => ((MobileRichEditorRoot)owner).SubmitCount++),
                };
                editorId = b.MountChild(selfId, 2u, 0u, editor);
            }

            editor.SubmitOnEnter = SubmitOnEnter;
            Editor = editor;
            EditorId = editorId;
            b.RenderChild(editor, editorId, paramsChanged: false, forceRender: true);
            b.CloseCol();
        }
    }

    internal sealed class GpuLayoutRenderer(RaviaGpuContext gpu) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public bool ComputeLayoutOnly(FrameArena arena) { gpu.ComputeLayout(arena); return true; }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            gpu.ComputeLayout(arena);
            return new RaviaRenderStats(1, arena.NodeCount, 1, 64);
        }

        public RaviaRenderStats RedrawCached() => new(1, 1, 1, 64);
    }
}
