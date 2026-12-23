using System.Runtime.CompilerServices;

namespace Ravia;

public unsafe sealed partial class FrameArena
{
    private readonly StyleScopeId[] _styleScopeStack = new StyleScopeId[StyleScopeChain.MaxDepth];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ResetStyleScopeStack()
    {
        Array.Clear(_styleScopeStack, 0, StyleScopeChain.MaxDepth);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal StyleScopeId GetStyleScopeAt(int index) => _styleScopeStack[index];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetStyleScopeAt(int index, StyleScopeId scopeId) => _styleScopeStack[index] = scopeId;

    internal StyleScopeChain SnapshotStyleScopeChain(byte depth, bool overflowed, ulong fingerprint)
    {
        if (depth == 0 && !overflowed)
        {
            return StyleScopeChain.Empty;
        }

        byte clamped = depth > StyleScopeChain.MaxDepth ? (byte)StyleScopeChain.MaxDepth : depth;
        return new StyleScopeChain(
            clamped,
            overflowed,
            fingerprint,
            clamped > 0 ? _styleScopeStack[0] : StyleScopeId.None,
            clamped > 1 ? _styleScopeStack[1] : StyleScopeId.None,
            clamped > 2 ? _styleScopeStack[2] : StyleScopeId.None,
            clamped > 3 ? _styleScopeStack[3] : StyleScopeId.None,
            clamped > 4 ? _styleScopeStack[4] : StyleScopeId.None,
            clamped > 5 ? _styleScopeStack[5] : StyleScopeId.None,
            clamped > 6 ? _styleScopeStack[6] : StyleScopeId.None,
            clamped > 7 ? _styleScopeStack[7] : StyleScopeId.None);
    }
}
