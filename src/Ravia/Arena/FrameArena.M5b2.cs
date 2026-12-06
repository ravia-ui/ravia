namespace Ravia;

public sealed unsafe partial class FrameArena
{
    /// <summary>
    /// Reads the active <see cref="VisualEffect"/> and <see cref="StyleFlags.ActiveMotionNoSnap"/> state
    /// currently bound to <paramref name="nodeIndex"/> in the active half-arena (0 B GC).
    /// </summary>
    internal bool TryGetActiveVisualEffect(
        uint nodeIndex,
        out VisualEffect effect,
        out bool hadActiveMotionNoSnap)
    {
        ThrowIfDisposed();
        if (nodeIndex >= _nodeCount)
        {
            effect = VisualEffect.Identity;
            hadActiveMotionNoSnap = false;
            return false;
        }

        ElementNode* node = GetActiveNodesPointer() + nodeIndex;
        hadActiveMotionNoSnap = (node->Style.Flags & StyleFlags.ActiveMotionNoSnap) != 0;
        uint fxIdx = node->Style.VisualEffectIndex;
        if (fxIdx != 0 && fxIdx <= _visualEffectCount)
        {
            effect = *(GetActiveVisualEffectsPointer() + (fxIdx - 1));
        }
        else
        {
            effect = VisualEffect.Identity;
        }

        return true;
    }

    /// <summary>
    /// Patches <paramref name="nodeIndex"/>'s post-layout <see cref="VisualEffect"/> and
    /// <see cref="StyleFlags.ActiveMotionNoSnap"/> flag in the active half-arena (0 B GC, 0 relayouts).
    /// Returns <c>false</c> cleanly without mutating the node if <see cref="MaxVisualEffects"/> is full.
    /// </summary>
    internal bool PatchNodeVisualEffect(
        uint nodeIndex,
        in VisualEffect effect,
        bool setActiveMotionNoSnap)
    {
        ThrowIfDisposed();
        if (nodeIndex >= _nodeCount)
        {
            return false;
        }

        ElementNode* node = GetActiveNodesPointer() + nodeIndex;
        VisualEffect sanitized = effect.Sanitize();
        if (sanitized.IsIdentity)
        {
            node->Style.VisualEffectIndex = 0;
            if (setActiveMotionNoSnap)
            {
                node->Style.Flags |= StyleFlags.ActiveMotionNoSnap;
            }
            else
            {
                node->Style.Flags &= ~StyleFlags.ActiveMotionNoSnap;
            }

            return true;
        }

        VisualEffect* effects = GetActiveVisualEffectsPointer();
        uint fxIdx = node->Style.VisualEffectIndex;
        if (fxIdx != 0 && fxIdx <= _visualEffectCount)
        {
            effects[fxIdx - 1] = sanitized;
        }
        else
        {
            if (_visualEffectCount >= MaxVisualEffects)
            {
                return false;
            }

            effects[_visualEffectCount] = sanitized;
            _visualEffectCount++;
            node->Style.VisualEffectIndex = _visualEffectCount;
        }

        if (setActiveMotionNoSnap)
        {
            node->Style.Flags |= StyleFlags.ActiveMotionNoSnap;
        }
        else
        {
            node->Style.Flags &= ~StyleFlags.ActiveMotionNoSnap;
        }

        return true;
    }
}
