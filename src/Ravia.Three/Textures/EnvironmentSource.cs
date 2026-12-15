namespace Ravia.Three;

/// <summary>Recipe and owned texture identity for a single renderer.</summary>
internal sealed class EnvironmentSource : Texture
{
    internal readonly WebGPURenderer Owner;
    internal readonly Texture? Input;
    internal readonly Scene? Scene;
    internal readonly float Sigma, Near, Far;
    internal readonly int Size;
    internal readonly Vector3 Position;
    internal TextureSlot? Published;
    // Refusals are scoped to one request, device and target budget state.
    internal ((int, int, int, int) Request, uint Epoch, long Cap, long Used, long Freed, int Purge)? Refusal;
    internal ((int, int, int, int), uint, long, long, long, int) RefusalKey =>
        (Current, Owner.ResyncEpoch, WebGPURenderer.MaxTargetBytes, Owner.Info.Render.TargetBytes,
            TextureBudget.FreedEpoch, Owner.Tracker.EnvironmentPurge);
    internal (int Request, int Source, int Pixels, int Filter) Signature;
    internal (int Request, int Source, int Pixels, int Filter) Current =>
        (PMREMVersion, Input?.Source.Id ?? 0, Input is CanvasTexture or VideoTexture ? 0 :
            Input?.Source is { Origin: not null } loaded ? loaded.DecodeGeneration : Input?.Source.Version ?? 0, Input?.PMREMVersion ?? 0);
    internal bool Ready => !IsDisposed && !Owner.IsDisposed && Published is { Resident: true, Evicting: false, LiveIndex: >= 0 } && Signature == Current;

    internal EnvironmentSource(WebGPURenderer renderer, Texture? input, Scene? scene = null, float sigma = 0,
        float near = .1f, float far = 100, int size = 256, Vector3 position = default)
        : base(null, mapping: ThreeConstants.CubeUVReflectionMapping, minFilter: ThreeConstants.LinearFilter,
            type: ThreeConstants.HalfFloatType, colorSpace: ColorSpace.LinearSRGB)
    {
        Owner = renderer;
        Input = input;
        Scene = scene;
        Sigma = sigma;
        Near = near;
        Far = far;
        Size = size;
        Position = position;
        FlipY = GenerateMipmaps = false;
    }

    internal void Queue()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ObjectDisposedException.ThrowIf(Owner.IsDisposed, Owner);
        if (!Ready) Owner.QueueEnvironment(this);
    }

    // Clones share both storage and lifetime with their target.
    public override Texture Clone() => this;

    public override void Dispose()
    {
        if (IsDisposed) return;
        Owner.CancelEnvironment(this);
        Published = null;
        base.Dispose();
    }
}
