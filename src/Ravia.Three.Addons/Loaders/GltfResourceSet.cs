using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Loaders;

/// <summary>Immutable resource identities shared by separately owned scene trees.</summary>
internal sealed class GltfResourceSet
{
    private int _owners = 1;
    private long _reserved;
    internal readonly GltfDocument Document;
    internal readonly List<BufferGeometry> Geometries = [];
    internal readonly List<Texture> Textures = [];
    internal readonly List<Material> OwnedMaterials = [];
    internal readonly List<string> Warnings = [];
    internal Material[] Materials = [];
    internal GltfSkin[] Skins = [];
    internal GltfAnimation[] Animations = [];
    internal AnimationClip[] Clips = [];

    /// <summary>The names by which clips find objects.</summary>
    internal GltfNames Names = null!;
    internal GltfTextures? Images;

    /// <summary>The KTX2 capability mask for KHR_texture_basisu images; <see langword="null"/> without a KTX2 loader.</summary>
    internal uint? Ktx2Mask;

    /// <summary>The KTX2 loader whose manager delivers re-opens and retargets of KHR_texture_basisu images.</summary>
    internal KTX2Loader? Ktx2Loader;

    /// <summary>Where the model was read from, and the transport that read it (KHR_texture_basisu re-open recipes).</summary>
    internal ModelAddress? Source;

    /// <inheritdoc cref="Source"/>
    internal GltfTransport? Transport;

    internal GltfResourceSet(GltfDocument document)
    {
        Document = document.Share();
    }

    internal void Charge(long amount)
    {
        Acquire(amount);
        _reserved += amount;
    }

    // The origin can outlive the last tree while its worker retires. Move its
    // prepaid reservation with the document lease, without a gap in either ledger.
    internal IDisposable TransferOrigin()
    {
        var document = Document.Share();
        try
        {
            var lease = new OriginLease(document);
            _reserved -= OriginBytes;
            return lease;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    internal const long OriginBytes = 2048;

    private sealed class OriginLease(GltfDocument document) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            document.Dispose();
            Return(OriginBytes);
        }
    }

    internal static void Acquire(long amount)
    {
        if (!AssetWorker.Retained.TryReserve(amount)) throw AssetFailure.Refused(amount, AssetWorker.Retained.Limit);
        if (F3Admission.Assets.TryReserve(amount)) return;
        AssetWorker.Retained.Release(amount);
        throw AssetFailure.Refused(amount, F3Admission.Assets.Limit);
    }

    internal static void Return(long amount)
    {
        AssetWorker.Retained.Release(amount);
        F3Admission.Assets.Release(amount);
    }

    internal void Retain()
    {
        int count;
        do
        {
            count = Volatile.Read(ref _owners);
            ObjectDisposedException.ThrowIf(count <= 0, this);
        }
        while (Interlocked.CompareExchange(ref _owners, checked(count + 1), count) != count);
    }

    internal void Release()
    {
        if (Interlocked.Decrement(ref _owners) != 0) return;
        foreach (var geometry in Geometries) geometry.Dispose();
        foreach (var material in OwnedMaterials) material.Dispose();
        foreach (var texture in Textures) texture.Dispose();
        Images?.Dispose();
        Document.Dispose();
        Return(_reserved);
    }
}
