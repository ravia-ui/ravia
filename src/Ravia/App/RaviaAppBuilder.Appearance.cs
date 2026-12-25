namespace Ravia;

public sealed partial class RaviaAppBuilder
{
    private List<IStyleProvider>? _styleProviders;
    private DesignSystemId _initialDesignSystemId;
    private ColorScheme? _initialColorScheme;

    /// <summary>
    /// Registers an immutable design-system <see cref="IStyleProvider"/> for live runtime appearance switching
    /// (zero reflection, NativeAOT trim-safe, zero overhead when unused).
    /// </summary>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="provider"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <see cref="IStyleProvider.Id"/> is invalid (<see cref="DesignSystemId.None"/>) or duplicates
    /// an already registered <see cref="DesignSystemId"/>.
    /// </exception>
    public RaviaAppBuilder UseStyleProvider(IStyleProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (!provider.Id.IsValid)
        {
            throw new ArgumentException("Style provider must declare a valid non-zero DesignSystemId.", nameof(provider));
        }

        _styleProviders ??= new List<IStyleProvider>(4);
        for (int i = 0; i < _styleProviders.Count; i++)
        {
            if (_styleProviders[i].Id == provider.Id)
            {
                throw new ArgumentException(
                    $"Duplicate design system registration for '{provider.Name}' (id={provider.Id.Value}).",
                    nameof(provider));
            }
        }

        _styleProviders.Add(provider);
        _isConfigured = true;
        return this;
    }

    /// <summary>
    /// Registers one or more immutable design-system <see cref="IStyleProvider"/> instances for live runtime
    /// appearance switching.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="providers"/> is empty, contains an invalid <see cref="DesignSystemId"/>,
    /// or contains duplicate normalized design-system identifiers.
    /// </exception>
    public RaviaAppBuilder UseStyleProviders(params ReadOnlySpan<IStyleProvider> providers)
    {
        if (providers.IsEmpty)
        {
            throw new ArgumentException("At least one IStyleProvider must be supplied.", nameof(providers));
        }

        for (int i = 0; i < providers.Length; i++)
        {
            _ = UseStyleProvider(providers[i]);
        }

        return this;
    }

    /// <summary>
    /// Selects the initial application default <see cref="DesignSystemId"/> (validated against registered
    /// <see cref="IStyleProvider"/>s when <see cref="BuildConfiguration"/> runs, independent of fluent call order).
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="initialSystem"/> is <see cref="DesignSystemId.None"/>.</exception>
    public RaviaAppBuilder UseDesignSystem(DesignSystemId initialSystem)
    {
        if (!initialSystem.IsValid)
        {
            throw new ArgumentException("Initial DesignSystemId must be valid and non-zero.", nameof(initialSystem));
        }

        _initialDesignSystemId = initialSystem;
        _isConfigured = true;
        return this;
    }

    /// <summary>
    /// Selects the initial application default <see cref="ColorScheme"/> (<see cref="ColorScheme.System"/>,
    /// <see cref="ColorScheme.Light"/>, or <see cref="ColorScheme.Dark"/>) independently of design-system providers.
    /// Valid even when zero <see cref="IStyleProvider"/> instances are registered.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="initialScheme"/> is not a defined <see cref="ColorScheme"/>.</exception>
    public RaviaAppBuilder UseColorScheme(ColorScheme initialScheme)
    {
        if (initialScheme is not (ColorScheme.System or ColorScheme.Light or ColorScheme.Dark))
        {
            throw new ArgumentOutOfRangeException(nameof(initialScheme), initialScheme, "Undefined ColorScheme value.");
        }

        _initialColorScheme = initialScheme;
        _isConfigured = true;
        return this;
    }

    /// <summary>
    /// Registers design-system <paramref name="providers"/> alongside optional initial application default
    /// <paramref name="initialSystem"/> and <paramref name="initialColorScheme"/> in a single fluent call.
    /// </summary>
    public RaviaAppBuilder UseAppearance(
        ReadOnlySpan<IStyleProvider> providers,
        DesignSystemId? initialSystem = null,
        ColorScheme? initialColorScheme = null)
    {
        _ = UseStyleProviders(providers);
        if (initialSystem.HasValue)
        {
            _ = UseDesignSystem(initialSystem.Value);
        }

        if (initialColorScheme.HasValue)
        {
            _ = UseColorScheme(initialColorScheme.Value);
        }

        return this;
    }

    private void BuildAppearanceConfiguration(
        out IStyleProvider[] styleProviders,
        out DesignSystemId initialDesignSystemId,
        out ColorScheme? initialColorScheme)
    {
        initialColorScheme = _initialColorScheme;
        if (_styleProviders is null || _styleProviders.Count == 0)
        {
            if (_initialDesignSystemId.IsValid)
            {
                throw new InvalidOperationException(
                    "UseDesignSystem requires at least one IStyleProvider registered via UseStyleProvider, UseStyleProviders, or UseAppearance.");
            }

            styleProviders = Array.Empty<IStyleProvider>();
            initialDesignSystemId = DesignSystemId.None;
            return;
        }

        styleProviders = _styleProviders.ToArray();
        if (_initialDesignSystemId.IsValid)
        {
            bool found = false;
            for (int i = 0; i < styleProviders.Length; i++)
            {
                if (styleProviders[i].Id == _initialDesignSystemId)
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                throw new ArgumentException(
                    $"Initial design system (id={_initialDesignSystemId.Value}) is not among the registered IStyleProvider instances.",
                    nameof(_initialDesignSystemId));
            }

            initialDesignSystemId = _initialDesignSystemId;
            return;
        }

        // Default to DesignSystemId.Default when registered; otherwise the first registered provider.
        for (int i = 0; i < styleProviders.Length; i++)
        {
            if (styleProviders[i].Id == DesignSystemId.Default)
            {
                initialDesignSystemId = DesignSystemId.Default;
                return;
            }
        }

        initialDesignSystemId = styleProviders[0].Id;
    }
}
