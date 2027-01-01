using System.Text;
using Xunit;

namespace Ravia.Runtime.Tests;

public sealed class M6a2RichTextTests
{
    [Fact]
    public void TextInputStateTable_TryGetSelectionAndSetSelection_ClampIndependentlyAndPreserveBackwardDirection()
    {
        var table = new TextInputStateTable();
        var ownerId = new ComponentId(slotIndex: 7, generation: 1);
        const uint key = 55u;

        // Mount a multiline slot containing multi-byte UTF-8 ("Hi 🌍!").
        byte[] utf8 = Encoding.UTF8.GetBytes("Hi 🌍!");
        _ = table.AcquireForRenderWithUtf8Sync(
            ownerId,
            key,
            utf8,
            applySyncUtf8: true,
            isPassword: false,
            isReadOnly: false,
            eventSlotId: 1,
            fontSize: 14f,
            lineHeight: 20f,
            fontWeight: 400,
            dpiScale: 1f,
            currentFrame: 1u,
            isMultiline: true);

        // Set backward selection from end (8) back to mid-emoji byte (5 -> clamps to 3).
        Assert.True(table.SetSelection(ownerId, key, anchorByte: utf8.Length, caretByte: 5, host: null));
        Assert.True(table.TryGetSelection(ownerId.Value, key, out int start, out int end, out int caret));
        Assert.Equal(3, start);
        Assert.Equal(utf8.Length, end);
        Assert.Equal(3, caret); // Backward selection preserved: caret == start < anchor!

        // Unknown slot returns false.
        Assert.False(table.TryGetSelection(ownerId.Value, 999u, out _, out _, out _));
        Assert.False(table.SetSelection(ownerId, 999u, 0, 0, host: null));
    }
}
