using Ravia.Three.Interop;

namespace Ravia.Three.SdfText;

/// <summary>Gives a text the text service of its component, which can be attached late.</summary>
internal interface ISdfTextOwner
{
    /// <summary>The host's text service.</summary>
    ITextMetricsProvider? TextMetrics { get; }
}

/// <summary>A 3D text: its content, its slots in the store, and one mesh per page it uses.</summary>
internal sealed class SdfTextObject(ISdfTextOwner owner) : IDisposable
{
    /// <summary>Size at which the engine shapes and draws glyphs.</summary>
    private const float FontPixels = 64;

    private readonly List<PageMesh> _meshes = [];
    private int[] _slots = [];
    private int _slotCount;
    private SdfTextStore? _store;
    private Color _color = new(1, 1, 1);

    internal ISdfTextOwner Owner { get; } = owner;

    /// <summary>
    /// The object in the scene. Not a <see cref="Group"/>, which would start its own render-order group.
    /// </summary>
    internal Object3D Root { get; } = new();

    internal string? Value { get; private set; }

    internal string? FontFamily { get; private set; }

    internal float FontSize { get; private set; } = 1;

    internal bool IsDirty { get; set; } = true;

    internal bool HasMissingGlyphs { get; set; }

    internal int Retries { get; set; }

    internal SdfTextError Error { get; set; }

    /// <summary><see cref="SdfTextStore.ReleasedCount"/> when the text last found no room.</summary>
    internal long WaitingSince { get; set; }

    /// <summary>The store's count of freed slots, and its frame, at that moment.</summary>
    internal long FreedBefore { get; set; }

    internal long FailedFrame { get; set; }

    /// <summary>Meshes in use (tests).</summary>
    internal int PagesUsed { get; private set; }

    /// <summary>Changes the content; true when something changed.</summary>
    internal bool Set(string? value, string? fontFamily, float fontSize)
    {
        if (string.Equals(value, Value, StringComparison.Ordinal) && fontSize.Equals(FontSize) &&
            string.Equals(fontFamily, FontFamily, StringComparison.Ordinal))
        {
            return false;
        }

        Value = value;
        FontFamily = fontFamily;
        FontSize = fontSize;
        Invalidate();
        return true;
    }

    /// <summary>Tints distance glyphs; colour glyphs keep their colours.</summary>
    internal bool SetColor(in Color color)
    {
        if (_color.Equals(color))
        {
            return false;
        }

        _color = color;
        foreach (PageMesh mesh in _meshes)
        {
            mesh.ApplyColor(in _color);
        }

        return true;
    }

    /// <summary>Asks for a new run with a fresh number of retries.</summary>
    internal void Invalidate()
    {
        IsDirty = true;
        Retries = 0;
    }

    /// <summary>Moves the text to the store of another canvas, or to none.</summary>
    internal void Attach(SdfTextStore? store)
    {
        if (ReferenceEquals(store, _store))
        {
            return;
        }

        if (_store is { } previous)
        {
            ReleaseSlots(previous, 0);
            Clear();
            previous.Remove(this);
        }

        _store = store;
        Error = SdfTextError.None;
        Invalidate();
        store?.Add(this);
    }

    /// <summary>Replaces the glyphs. <paramref name="slots"/> are already taken; the previous ones are given back.</summary>
    internal void Rebuild(ReadOnlySpan<int> slots, RaviaThreeTextGlyph[] glyphs, float firstBaseline)
    {
        SdfTextStore store = _store!;
        foreach (PageMesh mesh in _meshes)
        {
            mesh.Begin();
        }

        PagesUsed = 0;
        float scale = FontSize / FontPixels;
        for (int i = 0; i < slots.Length; i++)
        {
            ref readonly SdfTextStore.Slot slot = ref store[slots[i]];
            if (slot.Page < 0)
            {
                continue;
            }

            ref readonly RaviaThreeTextGlyph glyph = ref glyphs[i];
            MeshFor(slot.Page, store).Add(
                (glyph.X + slot.Left) * scale,
                (firstBaseline - glyph.Y + slot.Top) * scale,
                scale,
                in slot);
        }

        for (int i = 0; i < _meshes.Count; i++)
        {
            _meshes[i].End();
        }

        ReleaseSlots(store, slots.Length);
        if (_slots.Length < slots.Length)
        {
            _slots = new int[Math.Max(slots.Length, _slots.Length * 2)];
        }

        slots.CopyTo(_slots);
        _slotCount = slots.Length;
    }

    /// <summary>
    /// Copies what three.js reads from the mesh, not from its parent. Runs every canvas frame because <c>OnFrame</c>
    /// and code can change the root at any time.
    /// </summary>
    internal void SyncMeshes()
    {
        for (int i = 0; i < _meshes.Count; i++)
        {
            Mesh mesh = _meshes[i].Mesh;
            mesh.RenderOrder = Root.RenderOrder;
            mesh.FrustumCulled = Root.FrustumCulled;
            mesh.Layers = Root.Layers;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Attach(null);
        foreach (PageMesh mesh in _meshes)
        {
            mesh.Dispose();
        }

        _meshes.Clear();
    }

    /// <summary>Gives the slots back; <paramref name="next"/> is how many the text holds from now on.</summary>
    private void ReleaseSlots(SdfTextStore store, int next)
    {
        for (int i = 0; i < _slotCount; i++)
        {
            store.Release(_slots[i]);
        }

        if (_slotCount > next && !store.IsDisposed)
        {
            SdfTextStore.NotifyReleased();
        }

        _slotCount = 0;
    }

    private void Clear()
    {
        foreach (PageMesh mesh in _meshes)
        {
            mesh.Begin();
            mesh.End();
        }

        PagesUsed = 0;
    }

    private PageMesh MeshFor(int page, SdfTextStore store)
    {
        for (int i = 0; i < PagesUsed; i++)
        {
            if (_meshes[i].Page == page)
            {
                return _meshes[i];
            }
        }

        if (PagesUsed == _meshes.Count)
        {
            var added = new PageMesh();
            added.ApplyColor(in _color);
            _meshes.Add(added);
        }

        PageMesh mesh = _meshes[PagesUsed++];
        mesh.Use(page, store.Page(page), in _color);
        if (mesh.Mesh.Parent is null)
        {
            _ = Root.Add(mesh.Mesh);
        }

        return mesh;
    }

    /// <summary>The quads of one text on one page.</summary>
    private sealed class PageMesh : IDisposable
    {
        private readonly SdfTextMaterial _material = new();
        private Float32BufferAttribute _position = new(0, 3);
        private Float32BufferAttribute _uv = new(0, 2);
        private int _quads;

        internal PageMesh() => Mesh = new Mesh(new BufferGeometry(), _material);

        internal Mesh Mesh { get; }

        internal int Page { get; private set; } = -1;

        internal void ApplyColor(in Color color) => _material.Color = _material.ColorGlyphs ? new Color(1, 1, 1) : color;

        internal void Use(int page, SdfTextPage source, in Color color)
        {
            Page = page;
            _material.Map = source.Texture;
            _material.ColorGlyphs = source.Color;
            ApplyColor(in color);
        }

        internal void Begin()
        {
            _quads = 0;
            Page = -1;
        }

        internal void Add(float left, float top, float scale, in SdfTextStore.Slot slot)
        {
            if (_quads * 4 == _position.Count)
            {
                Grow();
            }

            float right = left + (slot.Width * scale);
            float bottom = top - (slot.Height * scale);
            float side = _material.ColorGlyphs ? 256 : 512;
            float u = slot.X / side;
            float v = slot.Y / side;
            float u2 = (slot.X + slot.Width) / side;
            float v2 = (slot.Y + slot.Height) / side;
            ReadOnlySpan<float> corners = [left, bottom, 0, right, bottom, 0, right, top, 0, left, top, 0];
            ReadOnlySpan<float> coordinates = [u, v2, u2, v2, u2, v, u, v];
            corners.CopyTo(_position.Array.AsSpan(_quads * 12));
            coordinates.CopyTo(_uv.Array.AsSpan(_quads * 8));
            _quads++;
        }

        internal void End()
        {
            if (_quads == 0)
            {
                // Out of the scene, so that its old vertices do not count for bounds. A page that is replaced later must not stay in memory.
                Mesh.RemoveFromParent();
                _material.Map = null;
                return;
            }

            Mesh.Geometry.SetDrawRange(0, _quads * 6);

            // Bounds read every vertex, so all unused ones move onto the last used one.
            Span<float> position = _position.Array;
            ReadOnlySpan<float> last = position.Slice((_quads * 12) - 3, 3);
            for (int i = _quads * 12; i < position.Length; i += 3)
            {
                last.CopyTo(position[i..]);
            }

            _position.NeedsUpdate = true;
            _uv.NeedsUpdate = true;
        }

        public void Dispose()
        {
            Mesh.Geometry.Dispose();
            _material.Dispose();
        }

        private void Grow()
        {
            int quads = Math.Max(16, _quads * 2);
            var position = new Float32BufferAttribute(quads * 4, 3);
            var uv = new Float32BufferAttribute(quads * 4, 2);
            _position.Array.CopyTo(position.Array, 0);
            _uv.Array.CopyTo(uv.Array, 0);
            var index = new ushort[quads * 6];
            for (int i = 0; i < quads; i++)
            {
                int vertex = i * 4;
                ReadOnlySpan<ushort> corners =
                [
                    (ushort)vertex, (ushort)(vertex + 1), (ushort)(vertex + 2),
                    (ushort)vertex, (ushort)(vertex + 2), (ushort)(vertex + 3),
                ];
                corners.CopyTo(index.AsSpan(i * 6));
            }

            _position = position;
            _uv = uv;
            _ = Mesh.Geometry.SetAttribute("position", position).SetAttribute("uv", uv).SetIndex(new Uint16BufferAttribute(index, 1));
        }
    }
}
