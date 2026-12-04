using System.Diagnostics.CodeAnalysis;

namespace Ravia;

/// <summary>
/// Marks a property on a <see cref="RaviaComponent"/> (or C# base component class) to be resolved from
/// the active <see cref="IServiceProvider"/> once on initial mount before <see cref="RaviaComponent.OnInitialized"/>
/// with zero runtime reflection and <c>0 B</c> steady-state GC.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class InjectAttribute : Attribute
{
    /// <summary>
    /// When <c>true</c>, leaves the property at <c>null</c>/<c>default</c> if the requested service is not
    /// registered instead of throwing <see cref="InvalidOperationException"/>.
    /// </summary>
    public bool Optional { get; set; }
}

/// <summary>
/// Marks the constructor to invoke during compile-time zero-reflection Constructor DI when a
/// <see cref="RaviaComponent"/> declares multiple accessible constructors.
/// </summary>
[AttributeUsage(AttributeTargets.Constructor, AllowMultiple = false, Inherited = false)]
public sealed class RaviaActivatorAttribute : Attribute
{
}

/// <summary>
/// Opts a <see cref="RaviaComponent"/> into owning a dedicated child DI scope created when the component
/// mounts, inherited by its <c>@inject</c> properties and descendant subtree, and disposed deterministically
/// when the component unmounts (or if its constructor throws).
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class RaviaScopedAttribute : Attribute
{
}

/// <summary>
/// Zero-dependency, non-boxing handle pairing a scoped <see cref="IServiceProvider"/> with an optional
/// <see cref="IDisposable"/> scope lifetime owned by <see cref="ComponentHost"/>.
/// </summary>
public readonly struct RaviaServiceScopeHandle : IDisposable
{
    private readonly IDisposable? _scope;

    /// <summary>Creates a scope handle wrapping <paramref name="services"/> and its owning <paramref name="scope"/>.</summary>
    /// <param name="services">Scoped service provider used to resolve services for the owning component subtree.</param>
    /// <param name="scope">Optional disposable scope released deterministically on component unmount.</param>
    public RaviaServiceScopeHandle(IServiceProvider services, IDisposable? scope = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        Services = services;
        _scope = scope;
    }

    /// <summary>Scoped service provider (or <c>null</c> for a default uninitialized handle).</summary>
    public IServiceProvider? Services { get; }

    /// <summary>True when this handle wraps a non-null <see cref="Services"/> provider.</summary>
    public bool HasServices => Services is not null;

    /// <summary>
    /// Adapts any external DI container scope (such as <c>Microsoft.Extensions.DependencyInjection.IServiceScope</c>
    /// or a <c>Jab</c> generated scope) in one line without adding NuGet dependencies to <c>Ravia</c> core.
    /// </summary>
    public static RaviaServiceScopeHandle From<TScope>(
        TScope scope,
        Func<TScope, IServiceProvider> serviceProviderSelector)
        where TScope : IDisposable
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(serviceProviderSelector);
        IServiceProvider provider = serviceProviderSelector(scope)
            ?? throw new InvalidOperationException("Scope selector returned a null IServiceProvider.");
        return new RaviaServiceScopeHandle(provider, scope);
    }

    /// <summary>Disposes the underlying DI scope if present.</summary>
    public void Dispose() => _scope?.Dispose();
}

/// <summary>
/// Optional zero-dependency scope factory interface that a root <see cref="IServiceProvider"/> may expose
/// to create child scopes for <see cref="RaviaScopedAttribute"/> components when no explicit delegate is
/// passed to <see cref="ComponentHost.ConfigureServices"/>.
/// </summary>
public interface IRaviaServiceScopeFactory
{
    /// <summary>Creates a new child DI scope handle owned by a mounted component.</summary>
    RaviaServiceScopeHandle CreateScope();
}

/// <summary>
/// Zero-reflection service resolution helpers invoked by <c>Ravia.Compiler</c> generated constructor
/// and <c>InjectServices</c> methods under NativeAOT.
/// </summary>
public static class RaviaServiceLookup
{
    /// <summary>
    /// Resolves a required service of type <typeparamref name="TService"/> from <paramref name="services"/>,
    /// throwing a descriptive <see cref="InvalidOperationException"/> when unconfigured or unregistered.
    /// </summary>
    public static TService GetRequired<TService>(IServiceProvider? services, Type consumerType)
    {
        ArgumentNullException.ThrowIfNull(consumerType);
        if (services is null)
        {
            throw new InvalidOperationException(
                $"Cannot resolve required service '{typeof(TService).FullName}' for component '{consumerType.FullName}': no IServiceProvider is configured on ComponentHost.");
        }

        object? resolved = services.GetService(typeof(TService));
        if (resolved is TService typed)
        {
            return typed;
        }

        throw new InvalidOperationException(
            $"Required service '{typeof(TService).FullName}' for component '{consumerType.FullName}' is not registered in the active IServiceProvider.");
    }

    /// <summary>
    /// Resolves an optional service of type <typeparamref name="TService"/> from <paramref name="services"/>,
    /// returning <c>default</c> when no provider is configured or the service is not registered.
    /// </summary>
    public static TService? GetOptional<TService>(IServiceProvider? services)
    {
        if (services is null)
        {
            return default;
        }

        return services.GetService(typeof(TService)) is TService typed ? typed : default;
    }

    /// <summary>
    /// Resolves an optional value-type service of type <typeparamref name="TService"/> from <paramref name="services"/>,
    /// returning <see langword="null"/> when no provider is configured or the service is not registered.
    /// </summary>
    public static TService? GetOptionalValue<TService>(IServiceProvider? services)
        where TService : struct
    {
        if (services is null)
        {
            return null;
        }

        return services.GetService(typeof(TService)) is TService typed ? typed : null;
    }

    /// <summary>
    /// Attempts to resolve <typeparamref name="TService"/> from <paramref name="services"/> without throwing.
    /// </summary>
    public static bool TryGet<TService>(
        IServiceProvider? services,
        [MaybeNullWhen(false)] out TService value)
    {
        if (services is not null && services.GetService(typeof(TService)) is TService typed)
        {
            value = typed;
            return true;
        }

        value = default;
        return false;
    }
}

internal sealed class EmptyServiceProvider : IServiceProvider
{
    internal static readonly EmptyServiceProvider Instance = new();

    private EmptyServiceProvider()
    {
    }

    public object? GetService(Type serviceType)
    {
        _ = serviceType;
        return null;
    }
}
