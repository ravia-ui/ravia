using System.Text;
using Ravia.Bridge;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>M5a1TypographyRichTextSelectionTests</c> cases, used by more than one suite.</summary>
internal static partial class M5a1TypographyRichTextSelectionTestsSupport
{
    internal sealed class InMemoryClipboard : IClipboard
    {
        public string Text { get; private set; } = string.Empty;

        public void WriteUtf8(ReadOnlySpan<byte> utf8)
        {
            Text = Encoding.UTF8.GetString(utf8);
        }

        public bool TryReadUtf8(Span<byte> destination, out int bytesWritten)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(Text);
            if (bytes.Length > destination.Length)
            {
                bytesWritten = 0;
                return false;
            }

            bytes.CopyTo(destination);
            bytesWritten = bytes.Length;
            return true;
        }
    }

    internal sealed class RootRichTextComponent : RaviaComponent
    {
        public int A { get; set; } = 12;
        public int B { get; set; } = 34;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { FontSize = 16f };
            b.BeginRichText(in s, default, selfId.Value, 1u);
            _ = b.AddRichTextSpan($"First={A}");
            _ = b.AddRichTextSpan(" / "u8);
            _ = b.AddRichTextSpan($"Second={B}");
            _ = b.EndRichText();
        }
    }

    internal sealed class MemoizedChildArea : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style areaStyle = Style.Default with { Direction = FlexDirection.Column };
            _ = b.BeginSelectionArea(in areaStyle, selfId.Value, 10u);
            Style t = Style.Default with { FontSize = 14f };
            _ = b.Text(in t, "ChildAreaText"u8, selfId.Value, 11u);
            _ = b.BeginSelectionOptOut(Style.Default, selfId.Value, 12u);
            _ = b.Text(in t, "ChildOptOutText"u8, selfId.Value, 13u);
            b.EndSelectionOptOut();
            b.EndSelectionArea();
        }
    }

    internal sealed class MultiAreaMemoizedScene : RaviaComponent
    {
        public bool ShowChildArea { get; set; } = true;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(400f), Height = Dimension.Px(300f) };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            Style area1 = Style.Default with { Direction = FlexDirection.Column };
            _ = b.BeginSelectionArea(in area1, selfId.Value, 2u);
            Style t = Style.Default with { FontSize = 14f };
            _ = b.Text(in t, "PrimaryAreaText"u8, selfId.Value, 3u);
            b.EndSelectionArea();

            if (ShowChildArea)
            {
                if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 1u, out MemoizedChildArea? child, out ComponentId childId))
                {
                    child = new MemoizedChildArea();
                    childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 1u, child);
                }

                b.RenderChild(child, childId, paramsChanged: false);
            }

            b.CloseCol();
        }
    }
}
