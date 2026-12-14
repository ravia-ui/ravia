using System.Runtime.InteropServices;
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>
/// Reused unmanaged buffers for one <c>ravia_three_renderer_submit</c> flush (plan F1b B3): draw items, material
/// records, uploads, releases, lights (plan m10b §6.3) and the upload staging bytes. Each buffer grows geometrically and never shrinks, so
/// steady-state frames allocate nothing; everything is freed in <see cref="Dispose"/>.
/// </summary>
internal sealed unsafe class DrawListWriter : IDisposable
{
    private NativeList<RaviaThreeDrawItem> _items;
    private NativeList<RaviaThreeMaterialRecord> _materials;
    private NativeList<RaviaThreeUpload> _uploads;
    private NativeList<RaviaThreeRelease> _releases;
    private NativeList<RaviaThreeLight> _lights;
    private byte* _staging;
    private nuint _stagingCapacity;
    private nuint _stagingLength;

    /// <summary>Number of draw items written this frame.</summary>
    public int ItemCount => _items.Count;

    /// <summary>Number of material records written this frame.</summary>
    public int MaterialCount => _materials.Count;

    /// <summary>Number of uploads written this frame.</summary>
    public int UploadCount => _uploads.Count;

    /// <summary>Number of releases written this frame.</summary>
    public int ReleaseCount => _releases.Count;

    /// <summary>Number of light records written this frame.</summary>
    public int LightCount => _lights.Count;

    /// <summary>Total capacity in bytes of every buffer (steady-state growth checks).</summary>
    public nuint CapacityBytes =>
        _items.CapacityBytes + _materials.CapacityBytes + _uploads.CapacityBytes + _releases.CapacityBytes + _lights.CapacityBytes + _stagingCapacity;

    /// <summary>Clears every buffer for a new frame (capacity kept).</summary>
    public void Reset()
    {
        _items.Count = 0;
        _materials.Count = 0;
        _uploads.Count = 0;
        _releases.Count = 0;
        _lights.Count = 0;
        _stagingLength = 0;
    }

    /// <summary>Appends a zeroed draw item and returns a pointer to it (valid until the next append).</summary>
    public RaviaThreeDrawItem* AddItem() => _items.Add();

    /// <summary>Appends a zeroed material record and returns a pointer to it (valid until the next append).</summary>
    public RaviaThreeMaterialRecord* AddMaterial() => _materials.Add();

    /// <summary>Appends a zeroed upload record and returns a pointer to it (valid until the next append).</summary>
    public RaviaThreeUpload* AddUpload() => _uploads.Add();

    /// <summary>Appends a zeroed light record and returns a pointer to it (valid until the next append).</summary>
    public RaviaThreeLight* AddLight() => _lights.Add();

    /// <summary>Appends a release record.</summary>
    public void AddRelease(uint kind, uint slot)
    {
        RaviaThreeRelease* r = _releases.Add();
        r->Kind = kind;
        r->Slot = slot;
    }

    /// <summary>
    /// Reserves <paramref name="bytes"/> of 8-byte aligned staging memory and returns its offset (resolve to a pointer
    /// with <see cref="StagingPointer"/> once all staging is done: growth moves the block).
    /// </summary>
    public nuint Stage(nuint bytes)
    {
        nuint offset = (_stagingLength + 7) & ~(nuint)7;
        nuint needed = offset + bytes;
        if (needed > _stagingCapacity)
        {
            nuint next = _stagingCapacity == 0 ? 4096 : _stagingCapacity;
            while (next < needed)
            {
                next *= 2;
            }

            _staging = (byte*)NativeMemory.Realloc(_staging, next);
            _stagingCapacity = next;
        }

        _stagingLength = needed;
        return offset;
    }

    /// <summary>Returns the address of a staging offset returned by <see cref="Stage"/>.</summary>
    public byte* StagingPointer(nuint offset) => _staging + offset;

    /// <summary>Base pointer of the draw items.</summary>
    public RaviaThreeDrawItem* Items => _items.Pointer;

    /// <summary>Base pointer of the material records.</summary>
    public RaviaThreeMaterialRecord* Materials => _materials.Pointer;

    /// <summary>Base pointer of the uploads.</summary>
    public RaviaThreeUpload* Uploads => _uploads.Pointer;

    /// <summary>Base pointer of the releases.</summary>
    public RaviaThreeRelease* Releases => _releases.Pointer;

    /// <summary>Base pointer of the light records.</summary>
    public RaviaThreeLight* Lights => _lights.Pointer;

    /// <summary>Frees every buffer.</summary>
    public void Dispose()
    {
        _items.Free();
        _materials.Free();
        _uploads.Free();
        _releases.Free();
        _lights.Free();
        NativeMemory.Free(_staging);
        _staging = null;
        _stagingCapacity = 0;
        _stagingLength = 0;
    }

    /// <summary>A growable unmanaged array of blittable records.</summary>
    private struct NativeList<T>
        where T : unmanaged
    {
        public T* Pointer;
        public int Count;
        private int _capacity;

        public readonly nuint CapacityBytes => (nuint)_capacity * (nuint)sizeof(T);

        public T* Add()
        {
            if (Count == _capacity)
            {
                int next = _capacity == 0 ? 64 : _capacity * 2;
                Pointer = (T*)NativeMemory.Realloc(Pointer, (nuint)next * (nuint)sizeof(T));
                _capacity = next;
            }

            T* p = Pointer + Count++;
            *p = default;
            return p;
        }

        public void Free()
        {
            NativeMemory.Free(Pointer);
            Pointer = null;
            Count = 0;
            _capacity = 0;
        }
    }
}
