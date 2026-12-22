using System.Runtime.InteropServices;
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>
/// Reused unmanaged buffers for one <c>ravia_three_renderer_submit</c> flush (plan F1b B3): draw items, material
/// records, uploads, releases, lights (plan m10b §6.3), texture and material-maps records (F2b §6.2–§6.3) and the
/// upload staging bytes. The record buffers grow geometrically and never shrink, so steady-state frames allocate nothing; a
/// large staging block left by a one-off geometry upload is freed after its submit (<see cref="TrimStaging"/>). Everything is freed in <see cref="Dispose"/>.
/// </summary>
/// <remarks>
/// Texture pixels are never staged here (plan F2b R13): a <see cref="DataTexture"/> array is pinned for the submit
/// (<see cref="AddPin"/>) and a decoded image is borrowed with a <see cref="SafeHandle.DangerousAddRef"/>
/// (<see cref="AddDecodedRef"/>); <see cref="ReleasePins"/> undoes both after the submit (and on every abandon path).
/// </remarks>
internal sealed unsafe partial class DrawListWriter : IDisposable
{
    private NativeList<RaviaThreeDrawItem> _items;
    private NativeList<RaviaThreeMaterialRecord> _materials;
    private NativeList<RaviaThreeUpload> _uploads;
    private NativeList<RaviaThreeRelease> _releases;
    private NativeList<RaviaThreeLight> _lights;
    private NativeList<RaviaThreeShadow> _shadows;
    private NativeList<RaviaThreeTexture> _textures;
    private NativeList<RaviaThreeMaterialMaps> _materialMaps;
    private GCHandle[] _pins = [];
    private int _pinCount;
    private SafeHandle?[] _decodedRefs = [];
    private int _decodedRefCount;
    private byte* _staging;
    private nuint _stagingCapacity;
    private nuint _stagingLength;
    private bool _stagingStreams;

    /// <summary>Staging kept for good; a larger block is kept only while consecutive frames fill it.</summary>
    internal const int StagingKeepBytes = 256 * 1024;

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
    /// <summary>Shadow records for this frame.</summary>
    public int ShadowCount => _shadows.Count;

    /// <summary>Number of texture records written this frame.</summary>
    public int TextureCount => _textures.Count;

    /// <summary>Number of material-maps records written this frame.</summary>
    public int MaterialMapCount => _materialMaps.Count;

    /// <summary>Number of arrays pinned for this frame's submit.</summary>
    public int PinCount => _pinCount;

    /// <summary>Number of decoded images borrowed for this frame's submit.</summary>
    public int DecodedRefCount => _decodedRefCount;

    /// <summary>Total capacity in bytes of every buffer (steady-state growth checks).</summary>
    public nuint CapacityBytes =>
        _items.CapacityBytes + _materials.CapacityBytes + _uploads.CapacityBytes + _releases.CapacityBytes + _lights.CapacityBytes + _shadows.CapacityBytes +
        _textures.CapacityBytes + _materialMaps.CapacityBytes + _stagingCapacity +
        _environment.CapacityBytes + _results.CapacityBytes + _dynamicDescriptors.CapacityBytes;

    /// <summary>Clears every buffer for a new frame (capacity kept).</summary>
    public void Reset()
    {
        _items.Count = 0;
        _materials.Count = 0;
        _uploads.Count = 0;
        _releases.Count = 0;
        _lights.Count = 0;
        _shadows.Count = 0;
        _textures.Count = 0;
        _materialMaps.Count = 0;
        ResetEnvironment();
        _stagingLength = 0;
        ReleasePins();
    }

    /// <summary>Appends a zeroed draw item and returns a pointer to it (valid until the next append).</summary>
    public RaviaThreeDrawItem* AddItem() => _items.Add();

    /// <summary>Appends a zeroed material record and returns a pointer to it (valid until the next append).</summary>
    public RaviaThreeMaterialRecord* AddMaterial() => _materials.Add();

    /// <summary>Appends a zeroed upload record and returns a pointer to it (valid until the next append).</summary>
    public RaviaThreeUpload* AddUpload() => _uploads.Add();

    /// <summary>Appends a zeroed light record and returns a pointer to it (valid until the next append).</summary>
    public RaviaThreeLight* AddLight() => _lights.Add();
    /// <summary>Shadow records for this frame.</summary>
    public RaviaThreeShadow* AddShadow() => _shadows.Add();

    /// <summary>Appends a zeroed texture record and returns a pointer to it (valid until the next append).</summary>
    public RaviaThreeTexture* AddTexture() => _textures.Add();

    /// <summary>Appends a zeroed material-maps record and returns a pointer to it (valid until the next append).</summary>
    public RaviaThreeMaterialMaps* AddMaterialMaps() => _materialMaps.Add();

    /// <summary>Pins <paramref name="array"/> until <see cref="ReleasePins"/> and returns the address of its first element.</summary>
    public nint AddPin(Array array)
    {
        if (_pinCount == _pins.Length)
        {
            Array.Resize(ref _pins, Math.Max(4, _pins.Length * 2));
        }

        GCHandle pin = GCHandle.Alloc(array, GCHandleType.Pinned);
        _pins[_pinCount++] = pin;
        return pin.AddrOfPinnedObject();
    }

    /// <summary>Records a decoded image whose <see cref="SafeHandle.DangerousAddRef"/> is released by <see cref="ReleasePins"/>.</summary>
    public void AddDecodedRef(SafeHandle handle)
    {
        if (_decodedRefCount == _decodedRefs.Length)
        {
            Array.Resize(ref _decodedRefs, Math.Max(4, _decodedRefs.Length * 2));
        }

        _decodedRefs[_decodedRefCount++] = handle;
    }

    /// <summary>Frees the pins and releases the decoded-image references of this frame (idempotent).</summary>
    public void ReleasePins()
    {
        for (int i = 0; i < _pinCount; i++)
        {
            _pins[i].Free();
            _pins[i] = default;
        }

        _pinCount = 0;
        for (int i = 0; i < _decodedRefCount; i++)
        {
            _decodedRefs[i]!.DangerousRelease();
            _decodedRefs[i] = null;
        }

        _decodedRefCount = 0;
    }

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

    /// <summary>
    /// After a submit: frees a staging block above <see cref="StagingKeepBytes"/> unless this and the previous frame both
    /// staged that much (streamed geometry keeps its block, so it does not reallocate every frame). Without this, a
    /// model's first upload leaves a power-of-two copy of its geometry behind.
    /// </summary>
    public void TrimStaging()
    {
        bool large = _stagingLength > StagingKeepBytes;
        if (_stagingCapacity > StagingKeepBytes && !(large && _stagingStreams)) FreeStaging();
        _stagingStreams = large;
    }

    private void FreeStaging()
    {
        NativeMemory.Free(_staging);
        _staging = null;
        _stagingCapacity = 0;
        _stagingLength = 0;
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
    /// <summary>Shadow records for this frame.</summary>
    public RaviaThreeShadow* Shadows => _shadows.Pointer;

    /// <summary>Base pointer of the texture records.</summary>
    public RaviaThreeTexture* Textures => _textures.Pointer;

    /// <summary>Base pointer of the material-maps records.</summary>
    public RaviaThreeMaterialMaps* MaterialMaps => _materialMaps.Pointer;

    /// <summary>Frees every buffer.</summary>
    public void Dispose()
    {
        _items.Free();
        _materials.Free();
        _uploads.Free();
        _releases.Free();
        _lights.Free();
        _shadows.Free();
        _textures.Free();
        _materialMaps.Free();
        DisposeEnvironment();
        ReleasePins();
        FreeStaging();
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
