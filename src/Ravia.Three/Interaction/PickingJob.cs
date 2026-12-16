using Ravia.Three.Interop;
using Ravia.Three.Loaders;

namespace Ravia.Three;

/// <summary>Each job is a distinct generation. Cancelled results are released by the last participant.</summary>
internal sealed class PickingJob
{
    private readonly WeakReference<BufferGeometry> _geometry;
    private readonly AttributeStamp _positions;
    private readonly AttributeStamp _indices;
    private readonly long _resident;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private bool _cancelled;
    private bool _finished;
    private ulong _result;

    internal int Id { get; }
    internal long Stamp { get; set; }
    internal ulong Handle { get; private set; }

    private PickingJob(BufferGeometry geometry, BufferAttribute positions, long resident)
    {
        Id = geometry.Id;
        _geometry = new(geometry);
        _positions = default(AttributeStamp).Capture(positions);
        _indices = default(AttributeStamp).Capture(geometry.Index);
        _resident = resident;
    }

    internal static PickingJob? Start(BufferGeometry geometry, BufferAttribute position, WebGPURenderer? renderer)
    {
        int count = geometry.Index?.Count ?? position.Count;
        count -= count % 3;
        long bytes = 4096L + (position.Count * 12L) + (count * 4L);
        // 32-byte nodes, at most n/2 + 1 nodes, one u32 per triangle and job metadata.
        long resident = 2048L + (count / 3 * 20L);
        if (!PickingBudget.TryStart(geometry.Id, bytes, resident))
        {
            return null;
        }

        try
        {
            var job = new PickingJob(geometry, position, resident);
            var xyz = new float[position.Count * 3];
            var indices = new uint[count];
            for (int i = 0; i < position.Count; ++i)
            {
                xyz[i * 3] = position.GetX(i);
                xyz[(i * 3) + 1] = position.GetY(i);
                xyz[(i * 3) + 2] = position.GetZ(i);
            }

            for (int i = 0; i < count; ++i)
            {
                indices[i] = (uint)(geometry.Index?.ReadIndex(i) ?? i);
            }

            _ = Task.Run(() => job.BuildAsync(xyz, indices, bytes, renderer));
            return job;
        }
        catch
        {
            PickingBudget.Finish(geometry.Id, bytes);
            PickingBudget.Release(resident);
            throw;
        }
    }

    private async Task BuildAsync(float[] xyz, uint[] indices, long bytes, WebGPURenderer? renderer)
    {
        ulong result = 0;
        try
        {
            await F3Admission.Heavy.WaitAsync(_stop.Token).ConfigureAwait(false);
            try
            {
                if (!_stop.IsCancellationRequested)
                {
                    result = Build(xyz, indices);
                }
            }
            finally
            {
                F3Admission.Heavy.Release();
            }
        }
        catch (OperationCanceledException) { }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        finally
        {
            PickingBudget.Finish(Id, bytes);
            lock (_gate)
            {
                _result = result;
                _finished = true;
                if (_cancelled)
                {
                    Release();
                }
                else
                {
                    renderer?.WakeFromAnyThread();
                }
            }
        }
    }

    private static unsafe ulong Build(float[] xyz, uint[] indices)
    {
        fixed (float* vertices = xyz)
        fixed (uint* items = indices)
        {
            return ThreeNative.BuildBvh(vertices, (uint)(xyz.Length / 3), items, (uint)indices.Length,
                out ulong handle) == ThreeNativeStatus.Ok ? handle : 0;
        }
    }

    internal bool Refresh()
    {
        if (!_geometry.TryGetTarget(out BufferGeometry? geometry) ||
            !_positions.Matches(geometry.GetAttribute("position")) ||
            !_indices.Matches(geometry.Index))
        {
            return false;
        }

        if (Handle != 0) return true;
        lock (_gate)
        {
            Handle = _result;
            return !_finished || Handle != 0;
        }
    }

    internal void Cancel()
    {
        lock (_gate)
        {
            if (_cancelled) return;
            _cancelled = true;
            if (_finished) Release();
            else _stop.Cancel();
        }
    }

    private void Release()
    {
        if (_result != 0) _ = ThreeNative.ReleaseBvh(_result);
        _stop.Dispose();
        PickingBudget.Release(_resident);
    }
}
