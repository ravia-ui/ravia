namespace Ravia.Compiler.Styling;

/// <summary>
/// Compile-time reference to a cross-system public stylesheet class inside a Razor <c>Class="..."</c> attribute.
/// </summary>
internal readonly record struct PublicClassRef(
    string Name,
    ulong Hash,
    bool HasHover,
    bool HasFocus,
    bool HasActive,
    bool HasDisabled,
    bool HasResponsive);

internal sealed partial class CompiledStyleSpec
{
    public List<PublicClassRef>? PublicClasses { get; private set; }

    public bool HasPublicClasses => PublicClasses is { Count: > 0 };

    public void AddPublicClass(PublicClassRef classRef)
    {
        PublicClasses ??= new List<PublicClassRef>(2);
        for (int i = 0; i < PublicClasses.Count; i++)
        {
            if (PublicClasses[i].Hash == classRef.Hash &&
                string.Equals(PublicClasses[i].Name, classRef.Name, StringComparison.Ordinal))
            {
                return;
            }
        }

        PublicClasses.Add(classRef);
    }

    public bool HasPublicClassHover
    {
        get
        {
            if (PublicClasses is null) return false;
            for (int i = 0; i < PublicClasses.Count; i++)
            {
                if (PublicClasses[i].HasHover) return true;
            }

            return false;
        }
    }

    public bool HasPublicClassFocus
    {
        get
        {
            if (PublicClasses is null) return false;
            for (int i = 0; i < PublicClasses.Count; i++)
            {
                if (PublicClasses[i].HasFocus) return true;
            }

            return false;
        }
    }

    public bool HasPublicClassActive
    {
        get
        {
            if (PublicClasses is null) return false;
            for (int i = 0; i < PublicClasses.Count; i++)
            {
                if (PublicClasses[i].HasActive) return true;
            }

            return false;
        }
    }

    public bool HasPublicClassDisabled
    {
        get
        {
            if (PublicClasses is null) return false;
            for (int i = 0; i < PublicClasses.Count; i++)
            {
                if (PublicClasses[i].HasDisabled) return true;
            }

            return false;
        }
    }

    public bool HasPublicClassResponsive
    {
        get
        {
            if (PublicClasses is null) return false;
            for (int i = 0; i < PublicClasses.Count; i++)
            {
                if (PublicClasses[i].HasResponsive) return true;
            }

            return false;
        }
    }
}

internal sealed partial class ParsedClassAttribute
{
    public Parsing.SourceSpan AttributeSpan { get; set; }

    public bool HasSplitLocalGradient
    {
        get
        {
            bool anyGradient = false;
            foreach (CompiledStyleSpec s in AllSpecs())
            {
                foreach (StyleDelta d in s.AllDeltas())
                {
                    if (d.HasAnyGradient)
                    {
                        anyGradient = true;
                        break;
                    }
                }

                if (anyGradient)
                {
                    break;
                }
            }

            if (!anyGradient)
            {
                return false;
            }

            if (Segments.Count > 1)
            {
                return true;
            }

            foreach (CompiledStyleSpec s in AllSpecs())
            {
                foreach (StyleDelta d in s.NonBaseDeltas())
                {
                    if (d.HasAnyGradient)
                    {
                        return true;
                    }
                }

                StyleDelta b = s.Base;
                if (b.HasAnyGradient && !b.GradientCleared &&
                    (!b.GradientKind.HasValue || b.GradientKind.Value == 0 ||
                     (!b.GradientFrom.HasValue && !b.GradientVia.HasValue && !b.GradientTo.HasValue)))
                {
                    return true;
                }
            }

            return false;
        }
    }

    public bool HasAnyPublicClass
    {
        get
        {
            foreach (CompiledStyleSpec s in AllSpecs())
            {
                if (s.HasPublicClasses) return true;
            }

            return false;
        }
    }

    public bool HasAnyPublicClassHoverOrActive
    {
        get
        {
            foreach (CompiledStyleSpec s in AllSpecs())
            {
                if (s.HasPublicClassHover || s.HasPublicClassActive) return true;
            }

            return false;
        }
    }

    public bool HasAnyPublicClassFocus
    {
        get
        {
            foreach (CompiledStyleSpec s in AllSpecs())
            {
                if (s.HasPublicClassFocus) return true;
            }

            return false;
        }
    }

    public bool HasAnyPublicClassDisabled
    {
        get
        {
            foreach (CompiledStyleSpec s in AllSpecs())
            {
                if (s.HasPublicClassDisabled) return true;
            }

            return false;
        }
    }

    public bool HasAnyPublicClassInteractiveState =>
        HasAnyPublicClassHoverOrActive || HasAnyPublicClassFocus || HasAnyPublicClassDisabled;

    public bool HasAnyPublicClassResponsive
    {
        get
        {
            foreach (CompiledStyleSpec s in AllSpecs())
            {
                if (s.HasPublicClassResponsive) return true;
            }

            return false;
        }
    }

    public bool HasAnyLocalStyleTokens
    {
        get
        {
            foreach (CompiledStyleSpec s in AllSpecs())
            {
                foreach (StyleDelta d in s.AllDeltas())
                {
                    if (d.HasAnyChanges) return true;
                }
            }

            return false;
        }
    }
}
