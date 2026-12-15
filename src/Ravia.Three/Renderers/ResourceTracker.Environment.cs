using Ravia.Three.Interop;

namespace Ravia.Three;

internal sealed unsafe partial class ResourceTracker
{
    private readonly List<Bake> _bakes = [];
    private long _scratchBytes;
    private readonly List<TextureSlot> _dependencies = [];
    internal int EnvironmentPurge { get; private set; }
    internal long BakeAttempts { get; private set; }
    internal bool Capturing { get; private set; }

    private readonly record struct Bake(EnvironmentSource Source, TextureSlot Slot, long Bytes, int Face,
        uint Input, (int Request, int Source, int Pixels, int Filter) Signature, int Index, uint Ordinal = 0, int Start = 0, int End = 0);

    private void PrepareGenerated(TextureSlot slot, EnvironmentSource source, DrawListWriter writer)
    {
        if (source.IsDisposed || Renderer != source.Owner) throw new InvalidOperationException("Environment target belongs to another renderer or has been disposed.");
        if (source.Ready && ReferenceEquals(source.Published, slot))
        {
            slot.AvailableFrame = Frame;
            return;
        }
        if (source.Refusal == source.RefusalKey) return;
        uint input = uint.MaxValue;
        int edge = source.Size;
        if (source.Input is { } texture)
        {
            input = texture is CubeTexture cube ? PrepareCube(cube, writer) : PrepareTexture(texture, writer);
            TextureSlot dependency = GetTextureSlot(texture);
            if (dependency.AvailableFrame != Frame) return;
            int width;
            if (texture is VideoTexture or CanvasTexture)
            {
                DynamicSlot dynamicSlot = FindDynamic(dependency);
                if (dynamicSlot.Index < 0 && !dependency.Resident) return;
                width = dynamicSlot.Index >= 0 ? dynamicSlot.Pixels.Width : dependency.Pixels.Width;
            }
            else
            {
                if (!dependency.Resident && !dependency.BytesCounted) return;
                width = texture.Width;
            }
            if (width <= 0) return;
            edge = texture is CubeTexture ? width : width / 4;
        }

        int cap = Math.Min(WebGPURenderer.IsMobilePlatform ? 256 : 512, MaxTextureDimension / 4);
        int face = 1 << System.Numerics.BitOperations.Log2((uint)Math.Clamp(edge, 16, cap));
        long bytes = 8L * 3 * Math.Max(face, 112) * 4 * face;
        long growth = Math.Max(0, bytes - _scratchBytes);
        if (!TryReserveWork(slot, bytes + growth, writer))
        {
            if (!slot.OverBudget || slot.OverBudgetEpoch != TextureBudget.FreedEpoch) FrameErrors++;
            slot.OverBudget = true;
            slot.OverBudgetEpoch = TextureBudget.FreedEpoch;
            return;
        }
        slot.OverBudget = false;
        _scratchBytes += growth;
        _bakes.Add(new(source, slot, bytes, face, input, source.Current, -1));
    }

    internal void WriteBakes(WebGPURenderer renderer, DrawListWriter writer)
    {
        // Discover the graph iteratively. Each capture can discover further generators through
        // a background, lighting override or ordinary map. A frame stamp deduplicates each node.
        uint ordinal = 0;
        for (int i = 0; i < _bakes.Count; i++)
        {
            Bake job = _bakes[i];
            if (job.Source.Scene is null) continue;
            int start = _dependencies.Count;
            Capturing = true;
            try
            {
                renderer.WriteCapture(job.Source, ++ordinal);
            }
            finally
            {
                Capturing = false;
            }
            _bakes[i] = job with { Ordinal = ordinal, Start = start, End = _dependencies.Count };
        }

        int pending = _bakes.Count;
        while (pending > 0)
        {
            int before = pending;
            for (int i = 0; i < _bakes.Count; i++)
            {
                Bake job = _bakes[i];
                if (job.Index != -1) continue;
                bool blocked = false;
                bool waiting = false;
                for (int j = job.Start; j < job.End; j++)
                {
                    TextureSlot input = _dependencies[j];
                    if (input.AvailableFrame == Frame) continue;
                    bool scheduled = false;
                    foreach (Bake other in _bakes)
                    {
                        if (other.Slot == input && other.Index == -1)
                        {
                            scheduled = true;
                            break;
                        }
                    }
                    if (scheduled) waiting = true;
                    else blocked = true;
                }
                if (waiting) continue;
                pending--;
                if (blocked)
                {
                    // A missing generation can wake the renderer when its decode or retry completes.
                    _bakes[i] = job with { Index = -2 };
                    continue;
                }
                var row = new RaviaThreeEnvironmentRecord
                {
                    Kind = 4,
                    Slot = job.Slot.Id,
                    Source = job.Input,
                    Flags = job.Ordinal != 0 ? 3u : job.Source.Input is CubeTexture ? 2u : 1u,
                    A = (uint)job.Face,
                    B = (uint)job.Source.PMREMVersion,
                    C = job.Ordinal
                };
                _bakes[i] = job with { Index = writer.AddEnvironment(row) };
                job.Slot.AvailableFrame = Frame;
            }
            if (pending == before) throw new InvalidOperationException("Recursive environment captures are unsupported.");
        }
    }

    internal void EndGenerated(bool success, DrawListWriter writer)
    {
        _dependencies.Clear();
        foreach (Bake job in _bakes)
        {
            ReleaseWork(job.Bytes, notify: false);
            if (!success || job.Index < 0 || job.Source.IsDisposed) continue;
            uint result = writer.EnvironmentResult(job.Index);
            if (result == 0) continue;
            BakeAttempts++;
            if (result == 2)
            {
                job.Source.Refusal = job.Source.RefusalKey;
                job.Source.Owner.CancelEnvironment(job.Source);
                continue;
            }
            job.Source.Refusal = null;
            TextureBudget.Count(job.Slot, job.Bytes);
            job.Slot.Resident = true;
            job.Source.Signature = job.Signature;
            job.Source.Published = job.Slot;
            job.Source.Image = new TextureImage(3 * Math.Max(job.Face, 112), 4 * job.Face);
            job.Source.Owner.CancelEnvironment(job.Source);
        }
        if (_scratchBytes > 0) ReleaseWork(_scratchBytes, notify: false);
        _scratchBytes = 0;
        _bakes.Clear();
    }

    internal void PurgeGenerated()
    {
        EnvironmentPurge++;
        if (_bakes.Count != 0 && Renderer is { } renderer) EndGenerated(false, renderer.Writer);
    }
}
