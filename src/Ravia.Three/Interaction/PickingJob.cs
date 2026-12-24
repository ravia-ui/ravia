using System.Runtime.InteropServices;
using Ravia.Three.Interop;
using Ravia.Three.Loaders;

namespace Ravia.Three;

/// <summary>
/// One build and its tree. Cancelled results are released by the last participant. Once its build ended, a job belongs to the
/// owner alone: cancelled, it can start again, which allocates nothing on the owner thread.
/// </summary>
internal sealed class PickingJob : IThreadPoolWorkItem
{
    private readonly WeakReference<BufferGeometry> _geometry = new(null!);
    private AttributeStamp _positions;
    private AttributeStamp _indices;
    private long _resident;

    // What the worker needs; it does not touch the job after publishing its result.
    private nint _copy;
    private int _vertices;
    private int _count;
    private long _bytes;
    private WebGPURenderer? _renderer;

    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private bool _cancelled;
    private bool _finished;
    private ulong _result;

    /// <summary>Builds started in this process (tests).</summary>
    internal static int Builds { get; private set; }

    /// <summary>Jobs created in this process; the others were used again (tests).</summary>
    internal static int Created { get; private set; }

    private PickingJob() => Created++;

    internal int Id { get; private set; }
    internal long Stamp { get; set; }
    internal ulong Handle { get; private set; }

    private void Reset(BufferGeometry geometry, BufferAttribute positions)
    {
        Id = geometry.Id;
        Handle = _result = 0;
        _cancelled = _finished = false;
        _geometry.SetTarget(geometry);
        _positions = _positions.Recapture(positions);
        _indices = _indices.Recapture(geometry.Index);
    }

    /// <summary>Starts a build in <paramref name="spare"/>, or in a new job.</summary>
    internal static unsafe PickingJob? Start(PickingJob? spare, BufferGeometry geometry, BufferAttribute position, WebGPURenderer? renderer, bool wakeWhenFree,
        out PickingStart answer)
    {
        int count = geometry.Index?.Count ?? position.Count;
        count -= count % 3;
        long bytes = 4096L + (position.Count * 12L) + (count * 4L);
        // 32-byte nodes, at most n/2 + 1 nodes, one u32 per triangle and job metadata.
        long resident = 2048L + (count / 3 * 20L);
        answer = PickingBudget.TryStart(geometry.Id, bytes, resident, wakeWhenFree ? renderer : null);
        if (answer != PickingStart.Started)
        {
            return null;
        }

        // The copy can be megabytes large and builds repeat while the camera moves, so it stays off the managed heap.
        void* copy = null;
        try
        {
            PickingJob job = spare ?? new PickingJob();
            job.Reset(geometry, position);
            int vertices = position.Count;
            copy = NativeMemory.Alloc((nuint)((vertices * 12L) + (count * 4L)));
            float* xyz = (float*)copy;
            uint* indices = (uint*)(xyz + (vertices * 3L));
            for (int i = 0; i < vertices; ++i)
            {
                xyz[i * 3] = position.GetX(i);
                xyz[(i * 3) + 1] = position.GetY(i);
                xyz[(i * 3) + 2] = position.GetZ(i);
            }

            for (int i = 0; i < count; ++i)
            {
                indices[i] = (uint)(geometry.Index?.ReadIndex(i) ?? i);
            }

            (job._copy, job._vertices, job._count) = ((nint)copy, vertices, count);
            (job._bytes, job._resident, job._renderer) = (bytes, resident, renderer);
            _ = ThreadPool.UnsafeQueueUserWorkItem(job, preferLocal: false);
            Builds++;
            return job;
        }
        catch
        {
            NativeMemory.Free(copy);
            WeakReference<WebGPURenderer>[] waiting = PickingBudget.Finish(geometry.Id, bytes);
            PickingBudget.Release(resident);
            PickingBudget.Wake(waiting);
            throw;
        }
    }

    void IThreadPoolWorkItem.Execute() => _ = BuildAsync();

    private async Task BuildAsync()
    {
        WebGPURenderer? renderer = _renderer;
        ulong result = 0;
        try
        {
            await F3Admission.Heavy.WaitAsync(_stop.Token).ConfigureAwait(false);
            try
            {
                if (!_stop.IsCancellationRequested)
                {
                    result = Build(_copy, _vertices, _count);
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
            Free(_copy);
            _renderer = null;
            WeakReference<WebGPURenderer>[] waiting = PickingBudget.Finish(Id, _bytes);
            lock (_gate)
            {
                _result = result;
                _finished = true;
                if (_cancelled)
                {
                    Release();
                    _stop.Dispose();
                }
                else
                {
                    renderer?.WakeFromAnyThread();
                }
            }

            PickingBudget.Wake(waiting);
        }
    }

    private static unsafe ulong Build(nint copy, int vertices, int count)
    {
        float* xyz = (float*)copy;
        return ThreeNative.BuildBvh(xyz, (uint)vertices, (uint*)(xyz + (vertices * 3L)), (uint)count,
            out ulong handle) == ThreeNativeStatus.Ok ? handle : 0;
    }

    private static unsafe void Free(nint copy) => NativeMemory.Free((void*)copy);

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

    /// <summary>Whether the worker still uses this job.</summary>
    internal bool Running
    {
        get
        {
            lock (_gate) return !_finished;
        }
    }

    /// <summary>Gives the tree back, or stops the build.</summary>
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
        PickingBudget.Release(_resident);
    }
}
