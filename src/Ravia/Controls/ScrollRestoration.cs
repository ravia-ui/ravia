using Ravia.Bridge;

namespace Ravia;

/// <summary>
/// Helpers for saving and restoring <see cref="RaviaScrollController"/> offsets via <see cref="IRestorationState"/>.
/// Runs strictly on save/restore lifecycle transitions (0 B steady-state GC during scrolling).
/// </summary>
/// <remarks>
/// For asynchronous <c>&lt;Virtualize&gt;</c> or network-populated lists where content height is initially <c>0</c>,
/// <c>ScrollStateTable</c> clamps pending <see cref="RaviaScrollController.ScrollTo"/> commands to <c>[0, MaxOffsetY]</c>
/// on the first layout pass. Capture the saved offset in <c>OnInitialized()</c> and apply <see cref="TryRestore"/>
/// (or <see cref="RaviaScrollController.ScrollTo"/>) once the initial asynchronous items have committed.
/// </remarks>
public static class ScrollRestoration
{
    /// <summary>
    /// Saves the current horizontal and vertical offsets of <paramref name="controller"/> into <paramref name="writer"/>
    /// under <c>"{keyPrefix}.x"</c> and <c>"{keyPrefix}.y"</c>.
    /// </summary>
    public static RestorationWriteStatus Save(
        RaviaScrollController controller,
        IRestorationWriter writer,
        string keyPrefix)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(writer);
        if (string.IsNullOrWhiteSpace(keyPrefix))
        {
            return RestorationWriteStatus.InvalidKey;
        }

        float x = float.IsFinite(controller.OffsetX) && controller.OffsetX > 0f ? controller.OffsetX : 0f;
        float y = float.IsFinite(controller.OffsetY) && controller.OffsetY > 0f ? controller.OffsetY : 0f;

        RestorationWriteStatus sx = writer.TrySetSingle($"{keyPrefix}.x", x);
        if (sx != RestorationWriteStatus.Ok)
        {
            return sx;
        }

        return writer.TrySetSingle($"{keyPrefix}.y", y);
    }

    /// <summary>
    /// Restores previously saved offsets from <paramref name="reader"/> into <paramref name="controller"/>
    /// by queueing a single <see cref="RaviaScrollController.ScrollTo"/> command.
    /// Returns <c>true</c> if at least one finite axis offset was found and applied.
    /// </summary>
    public static bool TryRestore(
        RaviaScrollController controller,
        IRestorationReader reader,
        string keyPrefix)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(reader);
        if (string.IsNullOrWhiteSpace(keyPrefix))
        {
            return false;
        }

        bool hasX = reader.TryGetSingle($"{keyPrefix}.x", out float x) && float.IsFinite(x) && x >= 0f;
        bool hasY = reader.TryGetSingle($"{keyPrefix}.y", out float y) && float.IsFinite(y) && y >= 0f;
        if (!hasX && !hasY)
        {
            return false;
        }

        controller.ScrollTo(hasX ? x : null, hasY ? y : null);
        return true;
    }

    /// <summary>
    /// Reads saved scroll offsets from <paramref name="reader"/> without applying them immediately
    /// (useful for asynchronous <c>&lt;Virtualize&gt;</c> feeds that apply the offset after data loads).
    /// </summary>
    public static bool TryReadOffsets(
        IRestorationReader reader,
        string keyPrefix,
        out float offsetX,
        out float offsetY)
    {
        ArgumentNullException.ThrowIfNull(reader);
        offsetX = 0f;
        offsetY = 0f;
        if (string.IsNullOrWhiteSpace(keyPrefix))
        {
            return false;
        }

        bool hasX = reader.TryGetSingle($"{keyPrefix}.x", out float x) && float.IsFinite(x) && x >= 0f;
        bool hasY = reader.TryGetSingle($"{keyPrefix}.y", out float y) && float.IsFinite(y) && y >= 0f;
        if (!hasX && !hasY)
        {
            return false;
        }

        offsetX = hasX ? x : 0f;
        offsetY = hasY ? y : 0f;
        return true;
    }
}
