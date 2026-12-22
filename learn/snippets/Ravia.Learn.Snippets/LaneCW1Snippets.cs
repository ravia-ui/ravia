namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked snippets demonstrating bounded zero-GC Undo/Redo, UAX #29 extended grapheme cluster
/// and Unicode word navigation, large UTF-8 paste clamping, and <see cref="ErrorBoundary"/> fault isolation.
/// </summary>
public static class LaneCW1Snippets
{
    public static void BufferUndoRedoAndGraphemes()
    {
        #region BufferUndoRedoAndGraphemes
        var buffer = new TextInputBuffer
        {
            IsMultiline = true,
            MaxLengthBytes = 256 * 1024,
        };

        // Rapid typing bursts coalesce automatically; whitespace-to-word transitions start a new Undo step.
        _ = buffer.InsertUtf8("h"u8);
        _ = buffer.InsertUtf8("i"u8);
        _ = buffer.InsertUtf8(" "u8);
        _ = buffer.InsertUtf8("👨‍👩‍👧‍👦"u8); // 25-byte ZWJ family cluster

        // MoveLeft steps across all 25 UTF-8 bytes of 👨‍👩‍👧‍👦 in one UAX #29 grapheme step (0 B GC).
        _ = buffer.MoveLeft(extendSelection: false);
        _ = buffer.DeleteForward(); // Removes entire 👨‍👩‍👧‍👦 cluster -> "hi "

        _ = buffer.Undo(); // Restores "hi 👨‍👩‍👧‍👦" and caret position
        _ = buffer.Redo(); // Re-applies deletion -> "hi "

        // Paste large UTF-8 payloads as a discrete, grapheme-clamped Undo step.
        _ = buffer.InsertPasteUtf8("Pasted multi-kilobyte log entry\n"u8);
        #endregion
    }

    public static int CountClustersAndStepWords(ReadOnlySpan<byte> utf8)
    {
        #region Utf8SegmentationApi
        int clusters = Utf8TextSegmentation.CountGraphemes(utf8);
        int secondWordByte = Utf8TextSegmentation.FindNextWordBoundary(utf8, byteIndex: 0);
        Utf8TextSegmentation.FindWordBoundsAt(utf8, secondWordByte, out int wordStart, out int wordEnd);
        _ = (wordStart, wordEnd);
        return clusters;
        #endregion
    }

    #region ProgrammaticErrorBoundaryCard
    public sealed class ResilientDashboardCard : RaviaComponent
    {
        private int _recoverKey;
        private bool _faulted;

        public bool IsFaulted => _faulted;

        public void RetrySubtree()
        {
            _faulted = false;
            _recoverKey++;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 1u, out ErrorBoundary? boundary, out ComponentId boundaryId))
            {
                boundary = new ErrorBoundary();
                boundaryId = b.MountChild(selfId, callSiteId: 1u, stableKey: 1u, boundary);
            }

            boundary.RecoverKey = _recoverKey;
            boundary.ChildContent = new RenderFragment(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
            {
                Style ok = Style.Default with
                {
                    Padding = new Edges(12f, 12f, 12f, 12f),
                    TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
                };
                _ = fb.Text(in ok, "Protected child subtree rendered at 0 B GC"u8, ownerId.Value, 10u);
            });
            boundary.OnError = new RaviaCallback<Exception>(this, static (owner, ex) =>
            {
                _ = ex;
                ((ResilientDashboardCard)owner)._faulted = true;
            });

            b.RenderChild(boundary, boundaryId, paramsChanged: true);
        }
    }
    #endregion
}
