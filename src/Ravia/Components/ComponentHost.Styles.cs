namespace Ravia;

public sealed partial class ComponentHost : IStyleInvalidationTarget
{
    private IStyleProvider? _activeStyleProvider;
    private uint _styleVersion;
    private StyleImpact _lastStyleImpact;

    /// <inheritdoc />
    public IStyleProvider? ActiveStyleProvider => _activeStyleProvider;

    /// <inheritdoc />
    public uint StyleVersion => _styleVersion;

    /// <summary>Most recent non-empty <see cref="StyleImpact"/> received via <see cref="InvalidateStyles"/>.</summary>
    public StyleImpact LastStyleImpact => _lastStyleImpact;

    /// <summary>
    /// Attaches or clears the active <see cref="IStyleProvider"/> for this host.
    /// Marks the mounted root dirty conservatively when the provider changes (upgraded to selective
    /// subtree invalidation in <c>A9b</c>; 0 B GC).
    /// </summary>
    public void AttachStyleProvider(IStyleProvider? provider, StyleImpact impact = StyleImpact.Full)
    {
        if (ReferenceEquals(_activeStyleProvider, provider))
        {
            return;
        }

        _activeStyleProvider = provider;
        uint nextVersion = unchecked(_styleVersion + 1u);
        if (nextVersion == 0u)
        {
            nextVersion = 1u;
        }

        InvalidateStyles(nextVersion, impact);
    }

    /// <inheritdoc />
    public void InvalidateStyles(uint version, StyleImpact impact)
    {
        if (impact == StyleImpact.None)
        {
            return;
        }

        _styleVersion = version != 0u ? version : unchecked(_styleVersion + 1u);
        if (_styleVersion == 0u)
        {
            _styleVersion = 1u;
        }

        _lastStyleImpact = impact;

        if ((impact & ~StyleImpact.PaletteOnly) != StyleImpact.None)
        {
            for (int slot = 1; slot <= _allocatedSlots; slot++)
            {
                if (_entries[slot].IsActive)
                {
                    MarkSlotDirty(slot);
                }
            }
        }
    }
}
