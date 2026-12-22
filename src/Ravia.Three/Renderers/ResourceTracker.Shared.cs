// Ravia shape (plan m10c F3a-3 K14): textures of one compressed source share one GPU texture per renderer. The first
// slot uploads the chain; another one sends a TEXF_SHARE record that names it, and native gives it its own colour view
// and sampler of the same texture. One slot of a group (its owner) counts the bytes; the others count none and point to
// it. When the owner goes, HandOver makes another slot the owner, as native does, so the bytes are never counted twice
// and never lost. A slot that holds no bytes keeps its owner in use, and a group is evicted as a whole.
using Ravia.Three.Interop;

namespace Ravia.Three;

internal sealed partial class TextureSlot
{
    private long _lastUsed;

    /// <summary>The slot that counts the bytes of the GPU texture this one shares, or <see langword="null"/>.</summary>
    internal TextureSlot? ShareOwner { get; set; }

    /// <summary>Whether other slots may point to this one (<see cref="ShareOwner"/>).</summary>
    internal bool Shares { get; set; }

    // The owner this slot shared with until the frame that uploads its replacement evicted that owner.
    private TextureSlot? _evictedOwner;

    /// <summary>This slot is uploading its own texture in the frame that evicts the one it shares.</summary>
    internal void LeaveEvictedShare() => (_evictedOwner, ShareOwner) = (ShareOwner, null);

    /// <summary>
    /// That upload was rolled back, so this slot still holds the shared texture natively: it is in the group again, and
    /// the replayed release of the evicted owner hands it the bytes.
    /// </summary>
    internal void RejoinEvictedShare()
    {
        if (_evictedOwner is not { } owner) return;
        (_evictedOwner, ShareOwner, owner.Shares) = (null, owner, true);
    }

    /// <summary>This slot shares no texture any more.</summary>
    internal void ForgetShare() => (_evictedOwner, ShareOwner) = (null, null);

    /// <summary>The <see cref="TextureBudget.RenderCounter"/> of the last render that drew a material using it (or a slot sharing its texture).</summary>
    internal long LastUsed
    {
        get => _lastUsed;
        set
        {
            _lastUsed = value;
            if (ShareOwner is { } owner) owner._lastUsed = value;
        }
    }
}

internal sealed unsafe partial class ResourceTracker
{
    /// <summary>
    /// Sends a share record for <paramref name="slot"/> when another slot of this renderer holds the current chain of
    /// <paramref name="source"/>, resident or uploaded earlier in this submit. No bytes are needed or reserved.
    /// </summary>
    private bool TryShare(TextureSlot slot, Texture texture, TextureSource source, CompressedChain chain, TexturePixels pixels, DrawListWriter writer)
    {
        if (chain.Format == ThreeAbi.TexRgba8 || FindSharer(slot, source, chain.Generation) is not { } from) return false;
        // Native releases before it uploads: a source evicted later in this frame would be gone.
        from.LastUsed = TextureBudget.RenderCounter;
        slot.AvailableFrame = Frame;
        WriteRecord(writer, slot, texture, pixels with { Flags = pixels.Flags | ThreeAbi.TexfShare }, from.Id, 0);
        AddStaged(new StagedTexture(slot, false, pixels, texture.Version, source, 0, false, null) { SharedWith = from, Generation = chain.Generation });
        return true;
    }

    private TextureSlot? FindSharer(TextureSlot slot, TextureSource source, int generation)
    {
        for (int i = 0; i < _stagedCount; i++)
        {
            ref StagedTexture s = ref _staged[i];
            if (s.Full && ReferenceEquals(s.Source, source) && s.Generation == generation) return s.Slot;
        }

        foreach (TextureSlot? other in _textures)
        {
            // A texture that moved to another source, or whose sampler is refused, drops its pixels in this very submit.
            if (other is { Resident: true, Evicting: false } && !ReferenceEquals(other, slot) && other.SourceId == source.Id &&
                other.Generation == generation && (other.Target is not { } t || (ReferenceEquals(t.Source, source) &&
                IsWrap(t.WrapS) && IsWrap(t.WrapT) && IsFilter(t.MagFilter) && IsFilter(t.MinFilter))))
            {
                return other;
            }
        }

        return null;
    }

    /// <summary>A share record was consumed: <paramref name="slot"/> left what it held and joined the group of <paramref name="from"/>.</summary>
    private void CommitShared(TextureSlot slot, TextureSlot from, in StagedTexture staged)
    {
        LeaveShare(slot);
        TextureBudget.Uncount(slot);
        slot.Bytes = 0;
        slot.ShareOwner = from.ShareOwner ?? from;
        slot.ShareOwner.Shares = true;
        slot.Resident = true;
        slot.OverBudget = false;
        slot.Pixels = staged.Pixels;
        slot.SourceId = staged.Source.Id;
        slot.SourceVersion = staged.Source.Version;
        slot.Generation = staged.Generation;
        staged.Source.Compressed?.Uploaded(staged.Generation);
    }

    /// <summary>
    /// Makes another slot of the group count the bytes of <paramref name="slot"/>, which points to it from then on.
    /// Only the bookkeeping changes, so it holds whether or not the submit that follows is consumed.
    /// </summary>
    private void HandOver(TextureSlot slot)
    {
        if (!slot.Shares) return;
        TextureSlot? next = null;
        foreach (TextureSlot? other in _textures)
        {
            // (A slot that already counts bytes is uploading a new image in this frame and is about to leave.)
            if (other is null || !ReferenceEquals(other.ShareOwner, slot) || other.BytesCounted) continue;
            next = other;
            break;
        }

        // A view disposed in this frame is no longer in the table, but native holds its texture until the next submit.
        next ??= PendingSharer(slot);
        if (next is null) return;
        (next.ShareOwner, next.Shares) = (null, true);
        lock (_releaseLock)
        {
            for (int i = 0; i < _pendingReleaseCount; i++)
            {
                if (_pendingReleases[i].Texture is { } pending && ReferenceEquals(pending.ShareOwner, slot)) pending.ShareOwner = next;
            }
        }

        foreach (TextureSlot? other in _textures)
        {
            if (other is null || !ReferenceEquals(other.ShareOwner, slot)) continue;
            // One that is about to leave follows too, because it stays when this frame fails.
            other.ShareOwner = next;
            // The bytes are as recent as their latest user.
            if (!other.BytesCounted) next.LastUsed = Math.Max(next.LastUsed, other.LastUsed);
        }

        slot.Shares = false;
        slot.ShareOwner = next;
        TextureBudget.Move(slot, next);
    }

    /// <summary>A view that shares the texture of <paramref name="owner"/> and is queued for release in the next submit.</summary>
    private TextureSlot? PendingSharer(TextureSlot owner)
    {
        if (!owner.Shares) return null;
        lock (_releaseLock)
        {
            for (int i = 0; i < _pendingReleaseCount; i++)
            {
                // (One that counts its own bytes was replacing the shared texture when it was disposed.)
                if (_pendingReleases[i].Texture is { BytesCounted: false } slot && ReferenceEquals(slot.ShareOwner, owner)) return slot;
            }
        }

        return null;
    }

    /// <summary>Takes <paramref name="slot"/> out of its group: native drops (or has dropped) its reference.</summary>
    private void LeaveShare(TextureSlot slot)
    {
        HandOver(slot);
        slot.ForgetShare();
    }

    /// <summary>Rolls the count of <paramref name="slot"/> back to what it was before an upload native did not take.</summary>
    private static void RestoreBytes(TextureSlot slot, long bytes, bool counted)
    {
        slot.RejoinEvictedShare();
        if (counted)
        {
            TextureBudget.Count(slot, bytes);
        }
        else
        {
            TextureBudget.Uncount(slot);
            slot.Bytes = 0;
        }
    }

    /// <summary>Evicts every slot that points to <paramref name="owner"/>, so that evicting it frees its bytes.</summary>
    private void EvictSharers(TextureSlot owner, ResourceTracker? requester, DrawListWriter? writer)
    {
        owner.ShareOwner = null;
        if (!owner.Shares) return;
        owner.Shares = false;
        for (int i = 0; i < _textures.Length; i++)
        {
            if (_textures[i] is not { } other || !ReferenceEquals(other.ShareOwner, owner)) continue;
            // (A slot that counts its own bytes is replacing the shared texture in this frame.)
            if (other.BytesCounted) other.LeaveEvictedShare();
            else EvictTexture(other, requester, writer);
        }
    }
}
