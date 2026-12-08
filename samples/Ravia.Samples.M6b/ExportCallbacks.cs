using Ravia.Samples.M6b.Native;

namespace Ravia.Samples.M6b;

/// <summary>
/// Bidirectional UniFFI host callback implementation used by <c>Ravia.Samples.M6b</c>.
/// </summary>
internal sealed class ExportCallbacks : JobHostCallbacks
{
    private readonly List<string> _stages = [];

    /// <summary>Gets the ordered progress stages received from Rust.</summary>
    public IReadOnlyList<string> Stages => _stages;

    /// <summary>Gets the number of tile renders served back to Rust.</summary>
    public int TilesRendered { get; private set; }

    /// <inheritdoc />
    public void OnProgress(double fraction, string stage)
    {
        lock (_stages)
        {
            _stages.Add($"{stage}@{fraction:F2}");
        }
    }

    /// <inheritdoc />
    public byte[] RenderTile(string tileId, uint width, uint height)
    {
        TilesRendered++;
        byte[] rgba = new byte[checked((int)(width * height * 4))];
        byte tag = (byte)(tileId.Length > 0 ? tileId[0] : 0x55);
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = tag;
            rgba[i + 1] = 0x40;
            rgba[i + 2] = 0x80;
            rgba[i + 3] = 0xFF;
        }

        return rgba;
    }
}
