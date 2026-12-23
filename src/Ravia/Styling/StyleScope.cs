namespace Ravia;

/// <summary>
/// Non-visual placement scope component pushing a named <c>@scope</c> (<see cref="StyleScopeId"/>)
/// onto the active <see cref="FrameBuilder"/> around <see cref="ChildContent"/> without emitting
/// any layout node or altering <see cref="FrameBuilder.OwnerId"/> callback ownership (0 B steady-state GC).
/// </summary>
public sealed class StyleScope : RaviaComponent
{
    private string _name = string.Empty;
    private StyleScopeId _cachedNameScopeId;
    private StyleScopeId _explicitScopeId;

    /// <summary>Case-sensitive <c>@scope</c> name (e.g., <c>"editor"</c>). Hashed once on mutation, never per frame.</summary>
    [Parameter]
    public string Name
    {
        get => _name;
        set
        {
            string normalized = value ?? string.Empty;
            if (!string.Equals(_name, normalized, StringComparison.Ordinal))
            {
                _name = normalized;
                _cachedNameScopeId = string.IsNullOrWhiteSpace(normalized)
                    ? StyleScopeId.None
                    : StyleScopeId.FromName(normalized);
            }
        }
    }

    /// <summary>
    /// Optional precomputed compile-time <see cref="StyleScopeId"/> fast path emitted by <c>Ravia.Compiler</c>
    /// (takes precedence over <see cref="Name"/> when valid; 0 B GC).
    /// </summary>
    [Parameter]
    public StyleScopeId ScopeId
    {
        get => _explicitScopeId;
        set => _explicitScopeId = value;
    }

    /// <summary>Child markup evaluated under this visual placement scope.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>Effective cached <see cref="StyleScopeId"/> pushed during <see cref="Render"/>.</summary>
    public StyleScopeId EffectiveScopeId => _explicitScopeId.IsValid ? _explicitScopeId : _cachedNameScopeId;

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        if (!ChildContent.HasValue)
        {
            return;
        }

        StyleScopeId scopeId = EffectiveScopeId;
        if (!scopeId.IsValid)
        {
            ChildContent.Invoke(ref b);
            return;
        }

        using StyleScopeHandle scope = b.PushStyleScope(scopeId);
        ChildContent.Invoke(ref b);
    }
}
