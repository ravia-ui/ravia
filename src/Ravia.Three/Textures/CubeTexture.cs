// Ported from three.js r186 (src/textures/CubeTexture.js), MIT License.
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
namespace Ravia.Three;

/// <summary>A cube texture with square faces in +X, −X, +Y, −Y, +Z, −Z order.</summary>
public class CubeTexture : Texture
{
    /// <summary>Creates a pending cube, or a complete cube of six matching RGBA byte or Half images.</summary>
    public CubeTexture(params TextureImage[] images)
        : base(null, mapping: ThreeConstants.CubeReflectionMapping)
    {
        ArgumentNullException.ThrowIfNull(images);
        FlipY = false;
        if (images.Length == 0)
        {
            return;
        }

        if (images.Length != 6 || images[0] is not { Width: > 0 } first)
        {
            throw new ArgumentException("Expected six non-empty faces.", nameof(images));
        }

        Type = first.Data is Half[]? ThreeConstants.HalfFloatType : ThreeConstants.UnsignedByteType;
        foreach (TextureImage image in images)
        {
            if (image is null || image.Width != first.Width || image.Height != first.Width ||
                (Type == ThreeConstants.HalfFloatType ? image.Data is not Half[] : image.Data is not byte[]) ||
                image.Data.Length != (long)first.Width * first.Width * 4)
            {
                throw new ArgumentException("Cube faces must be matching square RGBA images.", nameof(images));
            }
        }

        Source.Faces = [.. images];
        Source.Data = first;
        Source.LoadState = TextureLoadState.Ready;
    }

    /// <summary>All six faces, or an empty span before a complete load. The source is shared by clones.</summary>
    public ReadOnlySpan<TextureImage> Images => Source.Faces;

    internal void ApplyDecodeDefaults()
    {
        if (Source.DecodedType == ThreeConstants.HalfFloatType)
        {
            Type = Source.DecodedType;
            ColorSpace = ColorSpace.LinearSRGB;
            GenerateMipmaps = false;
            MinFilter = ThreeConstants.LinearFilter;
            MagFilter = ThreeConstants.LinearFilter;
        }
    }

    /// <inheritdoc/>
    public override CubeTexture Copy(Texture source)
    {
        base.Copy(source);
        if (Source.EnvironmentDecode is not null && Source.DecodeGeneration == 0)
        {
            // The six files' encoding may not yet be known when a scene clones its background.
            (Source.PendingCubes ??= []).Add(new WeakReference<CubeTexture>(this));
        }

        return this;
    }

    /// <inheritdoc/>
    public override CubeTexture Clone() => new CubeTexture().Copy(this);
}
