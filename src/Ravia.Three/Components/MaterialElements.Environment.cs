namespace Ravia.Three.Components;

public abstract partial class MaterialElement<TMaterial>
{
    private protected virtual bool ApplyEnvironment(bool fresh) => false;
}

public sealed partial class MeshBasicMaterial
{
    private Texture? _environment;

    /// <summary>The borrowed environment override. Null removes it.</summary>
    [Parameter]
    public Texture? EnvMap { get; set; }

    private Euler? _lastEnvMapRotation;
    /// <summary>The material's EnvMapRotation parameter.</summary>
    [Parameter]
    public Euler? EnvMapRotation { get; set; }

    private int? _lastCombine;
    /// <summary>The material's Combine parameter.</summary>
    [Parameter]
    public int? Combine { get; set; }

    private float? _lastReflectivity;
    /// <summary>The material's Reflectivity parameter.</summary>
    [Parameter]
    public float? Reflectivity { get; set; }

    private float? _lastRefractionRatio;
    /// <summary>The material's RefractionRatio parameter.</summary>
    [Parameter]
    public float? RefractionRatio { get; set; }

    private protected override bool ApplyEnvironment(bool fresh)
    {
        bool changed = ChangedMap(ref _environment, EnvMap);
        if (changed) Object.EnvMap = EnvMap;
        if (Changed(ref _lastEnvMapRotation, EnvMapRotation, fresh))
        {
            Object.EnvMapRotation = _lastEnvMapRotation!.Value;
            changed = true;
        }
        if (Changed(ref _lastCombine, Combine, fresh))
        {
            Object.Combine = _lastCombine!.Value;
            changed = true;
        }
        if (Changed(ref _lastReflectivity, Reflectivity, fresh))
        {
            Object.Reflectivity = _lastReflectivity!.Value;
            changed = true;
        }
        if (Changed(ref _lastRefractionRatio, RefractionRatio, fresh))
        {
            Object.RefractionRatio = _lastRefractionRatio!.Value;
            changed = true;
        }
        return changed;
    }
}

public sealed partial class MeshLambertMaterial
{
    private Texture? _environment;

    /// <summary>The borrowed environment override. Null removes it.</summary>
    [Parameter]
    public Texture? EnvMap { get; set; }

    private Euler? _lastEnvMapRotation;
    /// <summary>The material's EnvMapRotation parameter.</summary>
    [Parameter]
    public Euler? EnvMapRotation { get; set; }

    private int? _lastCombine;
    /// <summary>The material's Combine parameter.</summary>
    [Parameter]
    public int? Combine { get; set; }

    private float? _lastReflectivity;
    /// <summary>The material's Reflectivity parameter.</summary>
    [Parameter]
    public float? Reflectivity { get; set; }

    private float? _lastRefractionRatio;
    /// <summary>The material's RefractionRatio parameter.</summary>
    [Parameter]
    public float? RefractionRatio { get; set; }

    private protected override bool ApplyEnvironment(bool fresh)
    {
        bool changed = ChangedMap(ref _environment, EnvMap);
        if (changed) Object.EnvMap = EnvMap;
        if (Changed(ref _lastEnvMapRotation, EnvMapRotation, fresh))
        {
            Object.EnvMapRotation = _lastEnvMapRotation!.Value;
            changed = true;
        }
        if (Changed(ref _lastCombine, Combine, fresh))
        {
            Object.Combine = _lastCombine!.Value;
            changed = true;
        }
        if (Changed(ref _lastReflectivity, Reflectivity, fresh))
        {
            Object.Reflectivity = _lastReflectivity!.Value;
            changed = true;
        }
        if (Changed(ref _lastRefractionRatio, RefractionRatio, fresh))
        {
            Object.RefractionRatio = _lastRefractionRatio!.Value;
            changed = true;
        }
        return changed;
    }
}

public sealed partial class MeshPhongMaterial
{
    private Texture? _environment;

    /// <summary>The borrowed environment override. Null removes it.</summary>
    [Parameter]
    public Texture? EnvMap { get; set; }

    private Euler? _lastEnvMapRotation;
    /// <summary>The material's EnvMapRotation parameter.</summary>
    [Parameter]
    public Euler? EnvMapRotation { get; set; }

    private int? _lastCombine;
    /// <summary>The material's Combine parameter.</summary>
    [Parameter]
    public int? Combine { get; set; }

    private float? _lastReflectivity;
    /// <summary>The material's Reflectivity parameter.</summary>
    [Parameter]
    public float? Reflectivity { get; set; }

    private float? _lastRefractionRatio;
    /// <summary>The material's RefractionRatio parameter.</summary>
    [Parameter]
    public float? RefractionRatio { get; set; }

    private protected override bool ApplyEnvironment(bool fresh)
    {
        bool changed = ChangedMap(ref _environment, EnvMap);
        if (changed) Object.EnvMap = EnvMap;
        if (Changed(ref _lastEnvMapRotation, EnvMapRotation, fresh))
        {
            Object.EnvMapRotation = _lastEnvMapRotation!.Value;
            changed = true;
        }
        if (Changed(ref _lastCombine, Combine, fresh))
        {
            Object.Combine = _lastCombine!.Value;
            changed = true;
        }
        if (Changed(ref _lastReflectivity, Reflectivity, fresh))
        {
            Object.Reflectivity = _lastReflectivity!.Value;
            changed = true;
        }
        if (Changed(ref _lastRefractionRatio, RefractionRatio, fresh))
        {
            Object.RefractionRatio = _lastRefractionRatio!.Value;
            changed = true;
        }
        return changed;
    }
}

public abstract partial class StandardMaterialElement<TMaterial>
{
    private Texture? _environment;

    /// <summary>The borrowed environment override. Null removes it.</summary>
    [Parameter]
    public Texture? EnvMap { get; set; }

    private Euler? _lastEnvMapRotation;
    /// <summary>The material's EnvMapRotation parameter.</summary>
    [Parameter]
    public Euler? EnvMapRotation { get; set; }

    private protected override bool ApplyEnvironment(bool fresh)
    {
        bool changed = ChangedMap(ref _environment, EnvMap);
        if (changed) Object.EnvMap = EnvMap;
        if (Changed(ref _lastEnvMapRotation, EnvMapRotation, fresh))
        {
            Object.EnvMapRotation = _lastEnvMapRotation!.Value;
            changed = true;
        }
        return changed;
    }
}
