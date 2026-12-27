using Android.Content;
using Android.Content.Res;
using Android.Database;
using Android.OS;
using Android.Provider;

namespace Ravia.Host.Android;

/// <summary>
/// Shared reader for Android OS accessibility, Dynamic Type (<c>FontScale</c>), Light/Dark,
/// blur-disable, and Battery Saver preferences used by both <see cref="AndroidRaviaActivity"/>
/// and brownfield embedded <see cref="RaviaView"/> (<c>M16d.2</c> / <c>D9b</c>).
/// </summary>
internal static class AndroidAccessibilityPreferencesReader
{
    public static AccessibilityPreferences Query(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Configuration? cfg = context.Resources?.Configuration;
        bool isDark = cfg is not null && (cfg.UiMode & UiMode.NightMask) == UiMode.NightYes;
        float fontScale = cfg is not null && float.IsFinite(cfg.FontScale) && cfg.FontScale > 0f
            ? Math.Clamp(cfg.FontScale, 0.5f, 4.0f)
            : 1f;

        bool reduceMotion = false;
        bool reduceTransparency = false;
        bool highContrast = false;
        bool invertColors = false;

        ContentResolver? resolver = context.ContentResolver;
        if (resolver is not null)
        {
            try
            {
                float animScale = Settings.Global.GetFloat(resolver, Settings.Global.AnimatorDurationScale, 1f);
                reduceMotion = animScale <= 0f;
            }
            catch
            {
                // Ignore restricted Settings queries.
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                try
                {
                    // Check explicit developer/accessibility "disable_window_blurs" setting rather than
                    // WindowManager.IsCrossWindowBlurEnabled so Android emulators do not false-positive degrade glass.
                    reduceTransparency = Settings.Global.GetInt(resolver, "disable_window_blurs", 0) != 0;
                }
                catch
                {
                    // Ignore restricted Settings queries.
                }
            }

            try
            {
                highContrast = Settings.Secure.GetInt(resolver, "high_text_contrast_enabled", 0) != 0;
            }
            catch
            {
                // Ignore restricted Settings queries.
            }

            try
            {
                invertColors = Settings.Secure.GetInt(resolver, Settings.Secure.AccessibilityDisplayInversionEnabled, 0) != 0;
            }
            catch
            {
                // Ignore restricted Settings queries.
            }
        }

        bool lowPowerMode = false;
        try
        {
            if (context.GetSystemService(Context.PowerService) is PowerManager powerManager)
            {
                lowPowerMode = powerManager.IsPowerSaveMode;
            }
        }
        catch
        {
            // Ignore restricted PowerManager queries.
        }

        return new AccessibilityPreferences(
            prefersReducedMotion: reduceMotion,
            prefersReducedTransparency: reduceTransparency,
            prefersHighContrast: highContrast,
            invertColors: invertColors,
            systemColorScheme: isDark ? SystemColorScheme.Dark : SystemColorScheme.Light,
            osTextScale: fontScale,
            lowPowerMode: lowPowerMode);
    }
}

/// <summary>
/// Event-driven, JNI-peer-safe <see cref="ContentObserver"/> running on <see cref="Looper.MainLooper"/>
/// that watches live Android accessibility settings (<c>animator_duration_scale</c>,
/// <c>disable_window_blurs</c>, <c>high_text_contrast_enabled</c>, and
/// <c>accessibility_display_inversion_enabled</c>) at <c>0.0%</c> idle CPU while an Activity
/// is started or an embedded <see cref="RaviaView"/> is attached.
/// </summary>
internal sealed class AndroidAccessibilitySettingsObserver : ContentObserver
{
    private Action? _onChanged;
    private bool _registered;
    private int _detached;

    public AndroidAccessibilitySettingsObserver(Action onChanged)
        : base(new Handler(Looper.MainLooper!))
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        _onChanged = onChanged;
    }

    public void Register(ContentResolver? resolver)
    {
        if (_registered || resolver is null || Volatile.Read(ref _detached) != 0)
        {
            return;
        }

        bool anyRegistered = false;
        anyRegistered |= TryRegisterUri(resolver, Settings.Global.GetUriFor(Settings.Global.AnimatorDurationScale));
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            anyRegistered |= TryRegisterUri(resolver, Settings.Global.GetUriFor("disable_window_blurs"));
        }

        anyRegistered |= TryRegisterUri(resolver, Settings.Secure.GetUriFor("high_text_contrast_enabled"));
        anyRegistered |= TryRegisterUri(resolver, Settings.Secure.GetUriFor(Settings.Secure.AccessibilityDisplayInversionEnabled));
        _registered = anyRegistered;
    }

    public void Unregister(ContentResolver? resolver)
    {
        if (!_registered)
        {
            return;
        }

        _registered = false;
        if (resolver is null)
        {
            return;
        }

        try
        {
            resolver.UnregisterContentObserver(this);
        }
        catch
        {
            // Ignore already-unregistered observer during teardown.
        }
    }

    /// <summary>
    /// Unregisters from <paramref name="resolver"/> and detaches the managed callback without disposing
    /// the Java <see cref="ContentObserver"/> peer so any already-queued <see cref="Looper.MainLooper"/>
    /// dispatch becomes a safe no-op instead of crashing JNI peer resurrection.
    /// </summary>
    public void UnregisterAndDetach(ContentResolver? resolver)
    {
        Volatile.Write(ref _detached, 1);
        _onChanged = null;
        Unregister(resolver);
    }

    public override void OnChange(bool selfChange)
    {
        _ = selfChange;
        if (Volatile.Read(ref _detached) != 0)
        {
            return;
        }

        _onChanged?.Invoke();
    }

    private bool TryRegisterUri(ContentResolver resolver, global::Android.Net.Uri? uri)
    {
        if (uri is null)
        {
            return false;
        }

        try
        {
            resolver.RegisterContentObserver(uri, notifyForDescendants: false, this);
            return true;
        }
        catch
        {
            // Ignore restricted Settings URIs on locked-down OEM builds.
            return false;
        }
    }
}
