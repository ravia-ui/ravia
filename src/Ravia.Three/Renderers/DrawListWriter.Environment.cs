using Ravia.Three.Interop;

namespace Ravia.Three;

internal sealed unsafe partial class DrawListWriter
{
    private NativeList<RaviaThreeEnvironmentRecord> _environment;
    private NativeList<uint> _results;
    private NativeList<RaviaThreeTexture> _dynamicDescriptors;

    internal int AddEnvironment(in RaviaThreeEnvironmentRecord record)
    {
        int index = _environment.Count;
        *_environment.Add() = record;
        _results.Add();
        return index;
    }

    internal int AddDynamic(in RaviaThreeEnvironmentRecord record, in RaviaThreeTexture texture)
    {
        *_dynamicDescriptors.Add() = texture;
        return AddEnvironment(record);
    }

    internal uint EnvironmentResult(int index) => _results.Pointer[index];

    internal void ResolveEnvironment(ref RaviaThreeFrameDesc frame)
    {
        frame.EnvironmentCount = (uint)_environment.Count;
        frame.Environment = (ulong)_environment.Pointer;
        int dynamicIndex = 0;
        for (int i = 0; i < _environment.Count; i++)
        {
            ref var row = ref _environment.Pointer[i];
            if (row.Kind is 3 or 4 or 6)
                row.Result = (ulong)(_results.Pointer + i);
            if (row.Kind == 6)
            {
                row.Data = (ulong)(_dynamicDescriptors.Pointer + dynamicIndex++);
                row.Length = (ulong)sizeof(RaviaThreeTexture);
            }
        }
    }

    private void ResetEnvironment() => _environment.Count = _results.Count = _dynamicDescriptors.Count = 0;

    private void DisposeEnvironment()
    {
        _environment.Free();
        _results.Free();
        _dynamicDescriptors.Free();
    }
}
