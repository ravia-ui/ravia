using System.Runtime.InteropServices;
using Ravia.Three.Interop;

namespace Ravia.Three;

internal sealed unsafe partial class ResourceTracker
{
    private CubeStage[] _cubeStages = new CubeStage[4];
    private int _cubeCount;

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct CubeStage(TextureSlot Slot, DrawListWriter Writer, int Result,
        TextureSource Source, TexturePixels Pixels, int Version, long Prior, bool Counted, long Bytes);

    /// <summary>Stages one six-face transaction. A state-only update never needs to reacquire the decoded faces.</summary>
    internal uint PrepareCube(CubeTexture texture, DrawListWriter writer)
    {
        TextureSlot slot = GetTextureSlot(texture);
        if (Capturing) _dependencies.Add(slot);
        if (slot.FrameStamp == Frame)
        {
            return slot.Id;
        }

        slot.FrameStamp = Frame;
        slot.LastUsed = TextureBudget.RenderCounter;
        TextureSource source = texture.Source;
        bool loader = source.Origin.HasValue;
        ReadOnlySpan<TextureImage> faces = texture.Images;
        if (faces.IsEmpty)
        {
            if (loader)
            {
                DecodeScheduler.Request(source, Renderer);
            }

            return slot.Id;
        }

        var stamp = (texture.Version, source.Version, source.DecodeGeneration);
        if (slot.Rejected == stamp)
        {
            return slot.Id;
        }

        if (!DescribeCube(texture, faces, loader, out TexturePixels pixels, out int bpp))
        {
            slot.Rejected = stamp;
            FrameErrors++;
            return slot.Id;
        }

        bool full = !slot.Resident || slot.SourceId != source.Id || slot.Pixels != pixels ||
            (loader ? slot.Generation != source.DecodeGeneration : slot.SourceVersion != source.Version);
        if (!full && slot.Version == texture.Version)
        {
            slot.AvailableFrame = Frame;
            return slot.Id;
        }

        if (full && slot.OverBudget && slot.OverBudgetEpoch == TextureBudget.FreedEpoch && TextureBudget.RenderCounter < slot.RetryAt)
        {
            TexturesOverBudget = true;
            return slot.Id;
        }

        if (full && loader && !source.HasPixels)
        {
            DecodeScheduler.Request(source, Renderer);
            return slot.Id;
        }

        long prior = slot.Bytes;
        bool counted = slot.BytesCounted;
        long bytes = full ? 6 * TextureBudget.BytesOf(pixels.Width, pixels.Height, bpp,
            (pixels.Flags & ThreeAbi.TexfGenerateMipmaps) != 0) : 0;
        if (full && !TextureBudget.TryReserve(this, slot, (counted ? prior : 0) + bytes, writer))
        {
            if (!slot.OverBudget)
            {
                FrameErrors++;
            }

            TexturesOverBudget = slot.OverBudget = true;
            slot.OverBudgetEpoch = TextureBudget.FreedEpoch;
            slot.RetryAt = TextureBudget.EarliestIdleRender();
            TextureBudget.Wait(this);
            if (loader && source.PendingRenderers is not { Count: > 0 })
            {
                DecodeScheduler.FreeDecoded(source, unload: true);
            }

            return slot.Id;
        }

        // Resolve all six pixel pointers before writing any descriptors. Even an invalid last view
        // leaves the ordinary upload stream unchanged. The writer releases earlier leases in finally.
        Span<ulong> addresses = stackalloc ulong[6];
        ulong length = full ? (ulong)InputBytes(pixels.Format, pixels.Width, pixels.Height) : 0;
        if (full)
        {
            for (int i = 0; i < faces.Length; i++)
            {
                if (!loader)
                {
                    addresses[i] = (ulong)writer.AddPin(faces[i].Data!);
                    continue;
                }

                if (source.GetDecodedImage(i) is not { } image || image.Handle.IsClosed ||
                    image.Width != pixels.Width || image.Height != pixels.Height ||
                    !BorrowFace(writer, image, length, out addresses[i]))
                {
                    RestoreBytes(slot, prior, counted);
                    slot.Rejected = stamp;
                    FrameErrors++;
                    return slot.Id;
                }
            }

            if (loader)
            {
                DecodeScheduler.Claim(source, this);
            }
        }

        slot.AvailableFrame = Frame;
        int index = writer.AddEnvironment(new RaviaThreeEnvironmentRecord
        {
            Kind = 3,
            Slot = slot.Id,
            Flags = full ? 0u : 1u,
            A = (uint)writer.TextureCount,
            B = (uint)texture.Version,
        });
        for (int i = 0; i < (full ? 6 : 1); i++)
        {
            WriteRecord(writer, slot, texture, pixels, full ? addresses[i] : 0, length);
        }

        EnsureCapacity(ref _cubeStages, _cubeCount + 1);
        _cubeStages[_cubeCount++] = new CubeStage(slot, writer, index, source, pixels, texture.Version, prior, counted, bytes);
        return slot.Id;
    }

    private bool DescribeCube(CubeTexture texture, ReadOnlySpan<TextureImage> faces, bool loader,
        out TexturePixels pixels, out int bpp)
    {
        pixels = default;
        bpp = 0;
        if (faces.Length != 6 || !ReferenceEquals(texture.Image, faces[0]) || texture.Format != ThreeConstants.RGBAFormat ||
            texture.Type is not (ThreeConstants.UnsignedByteType or ThreeConstants.HalfFloatType))
        {
            return false;
        }

        for (int i = 0; i < faces.Length; i++)
        {
            TextureImage image = faces[i];
            if (loader != (image.Data is null) || image.Width != image.Height ||
                !TryDescribe(texture, image, image.Data, MaxTextureDimension, out TexturePixels candidate, out bpp) ||
                (i != 0 && pixels != candidate))
            {
                return false;
            }

            pixels = candidate;
        }

        return true;
    }

    private static bool BorrowFace(DrawListWriter writer, DecodedSourceImage image, ulong length, out ulong address)
    {
        bool added = false;
        image.Handle.DangerousAddRef(ref added);
        writer.AddDecodedRef(image.Handle);
        return image.TryGetPixels(out address, out ulong actual) && actual == length;
    }

    private void EndCubes(bool deferred, bool abandoned)
    {
        for (int i = 0; i < _cubeCount; i++)
        {
            CubeStage stage = _cubeStages[i];
            TextureSlot slot = stage.Slot;
            TextureSource source = stage.Source;
            if (slot.DeferredClaim is not null && slot.DeferredClaim != source) ReleaseClaim(slot);
            slot.DeferredClaim = deferred && !abandoned && stage.Bytes > 0 ? source : null;
            uint result = deferred ? 0 : stage.Writer.EnvironmentResult(stage.Result);
            if (result == 1)
            {
                slot.Version = stage.Version;
                slot.OverBudget = false;
                if (stage.Bytes > 0)
                {
                    TextureBudget.Count(slot, stage.Bytes);
                    slot.Resident = true;
                    slot.Pixels = stage.Pixels;
                    slot.SourceId = source.Id;
                    slot.SourceVersion = source.Version;
                    slot.Generation = source.DecodeGeneration;
                    DecodeScheduler.Uploaded(source, this);
                }
            }
            else
            {
                if (result == 2)
                {
                    slot.Rejected = (stage.Version, source.Version, source.DecodeGeneration);
                }

                if (stage.Bytes > 0)
                {
                    RestoreBytes(slot, stage.Prior, stage.Counted);
                    if (result == 2 || abandoned)
                    {
                        DecodeScheduler.Unclaim(source, this);
                    }
                }
            }

            _cubeStages[i] = default;
        }

        _cubeCount = 0;
    }
}
