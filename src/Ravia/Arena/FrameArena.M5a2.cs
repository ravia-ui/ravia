using System.Runtime.CompilerServices;

namespace Ravia;

public sealed unsafe partial class FrameArena
{
    /// <summary>Maximum number of <see cref="ImageCrop"/> side-table entries per half-arena (<c>512 × 32 B = 16,384 B</c>).</summary>
    public const int MaxImageCrops = 512;

    /// <summary>Maximum number of <see cref="GradientSpec"/> side-table entries per half-arena (<c>512 × 48 B = 24,576 B</c>).</summary>
    public const int MaxGradients = 512;

    /// <summary>Byte offset of <see cref="ImageCrop"/> side-table storage within a half-arena (<c>1,420,800</c>, 64-byte aligned).</summary>
    public const int ImageCropsSectionOffset = SelectionHighlightsSectionOffset + SelectionHighlightsSectionBytes;

    /// <summary>Reserved byte span of <see cref="ImageCrop"/> storage (<c>512 × 32 B = 16,384 B</c>, 64-byte aligned).</summary>
    public const int ImageCropsSectionBytes = MaxImageCrops * 32;

    /// <summary>Byte offset of <see cref="GradientSpec"/> side-table storage within a half-arena (<c>1,437,184</c>, 64-byte aligned).</summary>
    public const int GradientsSectionOffset = ImageCropsSectionOffset + ImageCropsSectionBytes;

    /// <summary>Reserved byte span of <see cref="GradientSpec"/> storage (<c>512 × 48 B = 24,576 B</c>, 64-byte aligned).</summary>
    public const int GradientsSectionBytes = MaxGradients * 48;

    private uint _imageCropCount;
    private uint _gradientCount;
    private uint _previousImageCropCount;
    private uint _previousGradientCount;

    /// <summary>Number of populated <see cref="ImageCrop"/> side-table entries in the active frame.</summary>
    public uint ImageCropCount => _imageCropCount;

    /// <summary>Number of populated <see cref="GradientSpec"/> side-table entries in the active frame.</summary>
    public uint GradientCount => _gradientCount;

    /// <summary>Number of <see cref="ImageCrop"/> entries preserved in the previous half-arena for memoization.</summary>
    public uint PreviousImageCropCount => _previousImageCropCount;

    /// <summary>Number of <see cref="GradientSpec"/> entries preserved in the previous half-arena for memoization.</summary>
    public uint PreviousGradientCount => _previousGradientCount;

    /// <summary>Read-only span over active <see cref="ImageCrop"/> side-table entries.</summary>
    public ReadOnlySpan<ImageCrop> ActiveImageCrops
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<ImageCrop>(GetActiveImageCropsPointer(), (int)_imageCropCount);
        }
    }

    /// <summary>Read-only span over active <see cref="GradientSpec"/> side-table entries.</summary>
    public ReadOnlySpan<GradientSpec> ActiveGradients
    {
        get
        {
            ThrowIfDisposed();
            return new ReadOnlySpan<GradientSpec>(GetActiveGradientsPointer(), (int)_gradientCount);
        }
    }

    /// <summary>Returns the optional <see cref="ImageCrop"/> attached to <paramref name="nodeIndex"/> (<c>O(1)</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetImageCrop(uint nodeIndex, out ImageCrop crop)
    {
        if (TryGetNodeExt(nodeIndex, out NodeExt ext))
        {
            ushort oneBased = ext.ImageCropIndex;
            if (oneBased != 0 && oneBased <= _imageCropCount)
            {
                crop = GetActiveImageCropsPointer()[oneBased - 1];
                return true;
            }
        }

        crop = default;
        return false;
    }

    /// <summary>Returns the optional <see cref="GradientSpec"/> attached to <paramref name="nodeIndex"/> (<c>O(1)</c>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetGradient(uint nodeIndex, out GradientSpec gradient)
    {
        if (TryGetNodeExt(nodeIndex, out NodeExt ext))
        {
            ushort oneBased = ext.GradientIndex;
            if (oneBased != 0 && oneBased <= _gradientCount)
            {
                gradient = GetActiveGradientsPointer()[oneBased - 1];
                return true;
            }
        }

        gradient = default;
        return false;
    }

    internal ImageCrop* GetActiveImageCropsPointer() => (ImageCrop*)(GetActiveHalfBase() + ImageCropsSectionOffset);
    internal ImageCrop* GetPreviousImageCropsPointer() => (ImageCrop*)(GetPreviousHalfBase() + ImageCropsSectionOffset);
    internal GradientSpec* GetActiveGradientsPointer() => (GradientSpec*)(GetActiveHalfBase() + GradientsSectionOffset);
    internal GradientSpec* GetPreviousGradientsPointer() => (GradientSpec*)(GetPreviousHalfBase() + GradientsSectionOffset);

    internal void SyncM5a2Counts(uint imageCropCount, uint gradientCount)
    {
        _imageCropCount = imageCropCount;
        _gradientCount = gradientCount;
    }
}
