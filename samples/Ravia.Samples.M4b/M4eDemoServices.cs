namespace Ravia.Samples.M4b;

/// <summary>Singleton application metadata service injected via compile-time Constructor DI and route DI.</summary>
public interface IAppInfoService
{
    /// <summary>Human-readable showcase name.</summary>
    string AppName { get; }

    /// <summary>Compile-time execution mode label.</summary>
    string RuntimeMode { get; }
}

/// <summary>Optional unregistered service contract demonstrating nullable DI parameters resolving to <c>null</c>.</summary>
public interface IOptionalBannerHint
{
    /// <summary>Optional banner text when registered.</summary>
    string Message { get; }
}

/// <summary>Observable singleton tracking live creation and deterministic disposal of <c>[RaviaScoped]</c> component scopes.</summary>
public interface IScopedAuditTracker : IRaviaObservable
{
    /// <summary>Total number of scoped component instances created.</summary>
    int TotalCreated { get; }

    /// <summary>Number of currently mounted, live scoped component instances.</summary>
    int ActiveCount { get; }

    /// <summary>Number of scoped component instances deterministically disposed on <c>OnUnmount()</c>.</summary>
    int DisposedCount { get; }

    /// <summary>Human-readable description of the most recent scope lifecycle transition.</summary>
    string LastEvent { get; }
}

/// <summary>Per-component scoped service created for each <c>[RaviaScoped]</c> card and shared with its descendants.</summary>
public interface IScopedSessionService
{
    /// <summary>Unique monotonically increasing scope identifier.</summary>
    int ScopeId { get; }

    /// <summary>Per-scope interactive counter incremented by the card.</summary>
    int ClickCount { get; }

    /// <summary>Increments <see cref="ClickCount"/> inside this component's isolated scope.</summary>
    void Increment();
}

/// <summary>Default singleton <see cref="IAppInfoService"/> implementation.</summary>
public sealed class AppInfoService : IAppInfoService
{
    /// <inheritdoc />
    public string AppName => "Ravia UI M4 Showcase";

    /// <inheritdoc />
    public string RuntimeMode => "NativeAOT · Microsoft.Extensions.DependencyInjection · 0 B GC";
}

/// <summary>Default observable <see cref="IScopedAuditTracker"/> implementation.</summary>
public sealed class ScopedAuditTracker : RaviaObservable, IScopedAuditTracker
{
    private int _nextScopeId;

    /// <inheritdoc />
    public int TotalCreated { get; private set; }

    /// <inheritdoc />
    public int ActiveCount { get; private set; }

    /// <inheritdoc />
    public int DisposedCount { get; private set; }

    /// <inheritdoc />
    public string LastEvent { get; private set; } = "No scopes mounted yet";

    internal int NextScopeId() => Interlocked.Increment(ref _nextScopeId);

    internal void RecordCreated(int scopeId)
    {
        TotalCreated++;
        ActiveCount++;
        LastEvent = $"Created scope #{scopeId}";
        NotifyChanged();
    }

    internal void RecordDisposed(int scopeId)
    {
        ActiveCount = Math.Max(0, ActiveCount - 1);
        DisposedCount++;
        LastEvent = $"Disposed scope #{scopeId} on OnUnmount()";
        NotifyChanged();
    }
}

/// <summary>Per-scope <see cref="IScopedSessionService"/> activated by <c>Microsoft.Extensions.DependencyInjection</c> and disposed on <c>OnUnmount()</c>.</summary>
public sealed class ScopedSessionService : IScopedSessionService, IDisposable
{
    private readonly ScopedAuditTracker _audit;
    private bool _disposed;

    /// <summary>Creates a scoped session instance wired by <c>AddScoped&lt;IScopedSessionService, ScopedSessionService&gt;()</c>.</summary>
    public ScopedSessionService(ScopedAuditTracker audit)
    {
        _audit = audit;
        ScopeId = _audit.NextScopeId();
        _audit.RecordCreated(ScopeId);
    }

    /// <inheritdoc />
    public int ScopeId { get; }

    /// <inheritdoc />
    public int ClickCount { get; private set; }

    /// <inheritdoc />
    public void Increment() => ClickCount++;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _audit.RecordDisposed(ScopeId);
    }
}

/// <summary>Pre-encoded multilingual BCP-47 string tables demonstrating live language switching and parent-tag fallback.</summary>
public static class DemoLocalization
{
    /// <summary>Creates the showcase <see cref="RaviaLocalization"/> instance with <c>en</c>, <c>pl</c>, <c>pl-PL</c>, and <c>de</c>.</summary>
    public static RaviaLocalization Create() =>
        new RaviaLocalization("en")
            .AddCulture("en", new()
            {
                ["page.title"] = "Dependency Injection & Live Localization",
                ["page.subtitle"] = "Zero-reflection compile-time Constructor DI, [RaviaScoped] deterministic disposal, custom @theme tokens, and 0 B GC BCP-47 localization.",
                ["l10n.section"] = "Reactive Localization (BCP-47 + Parent-Tag Fallback)",
                ["l10n.greeting"] = "Hello from Ravia UI!",
                ["l10n.parent_hint"] = "Defined in 'en' (fallback when a regional tag omits this key).",
                ["l10n.fallback_only"] = "Default-culture fallback string (present only in 'en').",
                ["l10n.active_label"] = "Active culture",
                ["l10n.epoch_label"] = "Epoch",
                ["di.section"] = "Compile-Time Constructor DI & [RaviaScoped] Lifetimes",
                ["di.singleton_label"] = "Singleton service",
                ["di.optional_missing"] = "Optional IOptionalBannerHint: null (unregistered)",
                ["di.mount_a"] = "Mount Card A",
                ["di.unmount_a"] = "Unmount Card A",
                ["di.mount_b"] = "Mount Card B",
                ["di.unmount_b"] = "Unmount Card B",
                ["di.card_title"] = "Scoped Component",
                ["di.increment"] = "+1 Scoped Click",
                ["di.descendant_prefix"] = "Descendant inherited scope",
                ["di.theme_tip"] = "Tip: Press T anywhere to swap custom RaviaThemeTokens.Light / Dark (brand-teal & brand-coral) in O(1).",
            })
            .AddCulture("pl", new()
            {
                ["page.title"] = "Wstrzykiwanie Zależności i Lokalizacja na Żywo",
                ["page.subtitle"] = "Compile-time Constructor DI bez refleksji, deterministyczne zwalnianie [RaviaScoped], własne tokeny @theme i lokalizacja BCP-47 (0 B GC).",
                ["l10n.section"] = "Reaktywna Lokalizacja (BCP-47 + Fallback do Języka Bazowego)",
                ["l10n.greeting"] = "Cześć z Ravia UI!",
                ["l10n.parent_hint"] = "Zdefiniowane w 'pl' — dziedziczone automatycznie przez regionalny tag 'pl-PL'.",
                ["l10n.active_label"] = "Aktywny język",
                ["l10n.epoch_label"] = "Epoka",
                ["di.section"] = "Compile-Time Constructor DI i Zakresy [RaviaScoped]",
                ["di.singleton_label"] = "Usługa singleton",
                ["di.optional_missing"] = "Opcjonalny IOptionalBannerHint: null (niezarejestrowany)",
                ["di.mount_a"] = "Zamontuj Kartę A",
                ["di.unmount_a"] = "Odmontuj Kartę A",
                ["di.mount_b"] = "Zamontuj Kartę B",
                ["di.unmount_b"] = "Odmontuj Kartę B",
                ["di.card_title"] = "Komponent Zakresowy",
                ["di.increment"] = "+1 Kliknięcie w Zakresie",
                ["di.descendant_prefix"] = "Potomek odziedziczył zakres",
                ["di.theme_tip"] = "Wskazówka: Naciśnij T, aby przełączyć własny motyw RaviaThemeTokens.Light / Dark w O(1).",
            })
            .AddCulture("pl-PL", new()
            {
                // Regional override: only overrides greeting; parent_hint falls back to 'pl', fallback_only falls back to 'en'!
                ["l10n.greeting"] = "Dzień dobry z Polski (regionalny override pl-PL)!",
            })
            .AddCulture("de", new()
            {
                ["page.title"] = "Dependency Injection & Live-Lokalisierung",
                ["page.subtitle"] = "Reflexionsfreies Compile-Time Constructor DI, deterministisches [RaviaScoped]-Dispose, eigene @theme-Tokens und 0 B GC BCP-47-Lokalisierung.",
                ["l10n.section"] = "Reaktive Lokalisierung (BCP-47 + Fallback-Kette)",
                ["l10n.greeting"] = "Hallo aus Ravia UI!",
                ["l10n.parent_hint"] = "Definiert in 'de' (Sprach-spezifischer Text).",
                ["l10n.active_label"] = "Aktive Sprache",
                ["l10n.epoch_label"] = "Epoche",
                ["di.section"] = "Compile-Time Constructor DI & [RaviaScoped]-Lebenszyklen",
                ["di.singleton_label"] = "Singleton-Dienst",
                ["di.optional_missing"] = "Optionaler IOptionalBannerHint: null (nicht registriert)",
                ["di.mount_a"] = "Karte A einhängen",
                ["di.unmount_a"] = "Karte A aushängen",
                ["di.mount_b"] = "Karte B einhängen",
                ["di.unmount_b"] = "Karte B aushängen",
                ["di.card_title"] = "Scoped-Komponente",
                ["di.increment"] = "+1 Scoped-Klick",
                ["di.descendant_prefix"] = "Kindkomponente nutzt Scope",
                ["di.theme_tip"] = "Tipp: Drücke T für einen O(1)-Wechsel zwischen RaviaThemeTokens.Light und Dark.",
            });
}
