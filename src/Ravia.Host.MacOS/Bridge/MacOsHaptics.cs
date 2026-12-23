using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia.Host.MacOS.Bridge;

/// <summary>
/// Zero-GC, NativeAOT-safe macOS Force Touch trackpad <see cref="IHaptics"/> adapter backed by AppKit
/// <c>NSHapticFeedbackManager.defaultPerformer</c> (<c>performFeedbackPattern:performanceTime:</c>).
/// </summary>
internal sealed class MacOsHaptics : IHaptics
{
    /// <summary>AppKit <c>NSHapticFeedbackPatternGeneric</c> (<c>0</c>).</summary>
    internal const nint NsHapticFeedbackPatternGeneric = 0;

    /// <summary>AppKit <c>NSHapticFeedbackPatternAlignment</c> (<c>1</c>).</summary>
    internal const nint NsHapticFeedbackPatternAlignment = 1;

    /// <summary>AppKit <c>NSHapticFeedbackPatternLevelChange</c> (<c>2</c>).</summary>
    internal const nint NsHapticFeedbackPatternLevelChange = 2;

    /// <summary>AppKit <c>NSHapticFeedbackPerformanceTimeDefault</c> (<c>0</c>).</summary>
    internal const nuint NsHapticFeedbackPerformanceTimeDefault = 0;

    private static nint s_managerClass;
    private static nint s_selDefaultPerformer;
    private static nint s_selPerformFeedback;
    private static bool s_resolved;

    private readonly IBridgeHostContext _context;
    private readonly Func<nint, nuint, bool>? _performerOverride;

    public MacOsHaptics(IBridgeHostContext context, Func<nint, nuint, bool>? performerOverride = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _performerOverride = performerOverride;
    }

    public bool IsSupported
    {
        get
        {
            if (_context.ApplicationHandle == 0)
            {
                return false;
            }

            if (_performerOverride is not null)
            {
                return true;
            }

            return OperatingSystem.IsMacOS() && EnsureSelectorsResolved();
        }
    }

    /// <summary>Maps portable <see cref="HapticFeedbackKind"/> values to AppKit <c>NSHapticFeedbackPattern</c> constants.</summary>
    internal static nint MapPattern(HapticFeedbackKind kind) => kind switch
    {
        HapticFeedbackKind.Selection => NsHapticFeedbackPatternAlignment,
        HapticFeedbackKind.ImpactLight => NsHapticFeedbackPatternAlignment,
        HapticFeedbackKind.ImpactMedium => NsHapticFeedbackPatternGeneric,
        HapticFeedbackKind.ImpactHeavy => NsHapticFeedbackPatternLevelChange,
        HapticFeedbackKind.Success => NsHapticFeedbackPatternGeneric,
        HapticFeedbackKind.Warning => NsHapticFeedbackPatternLevelChange,
        HapticFeedbackKind.Error => NsHapticFeedbackPatternLevelChange,
        _ => NsHapticFeedbackPatternGeneric,
    };

    public bool Trigger(HapticFeedbackKind kind)
    {
        if (_context.ApplicationHandle == 0 || !_context.IsMainThread)
        {
            return false;
        }

        nint pattern = MapPattern(kind);
        if (_performerOverride is not null)
        {
            return _performerOverride(pattern, NsHapticFeedbackPerformanceTimeDefault);
        }

        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        return TriggerNative(pattern);
    }

    [ExcludeFromCodeCoverage]
    private static bool EnsureSelectorsResolved()
    {
        if (!Volatile.Read(ref s_resolved))
        {
            ObjCRuntime.EnsureFrameworksLoaded();
            s_managerClass = ObjCRuntime.GetClass("NSHapticFeedbackManager");
            s_selDefaultPerformer = ObjCRuntime.RegisterSelector("defaultPerformer");
            s_selPerformFeedback = ObjCRuntime.RegisterSelector("performFeedbackPattern:performanceTime:");
            Volatile.Write(ref s_resolved, true);
        }

        return s_managerClass != 0 && s_selDefaultPerformer != 0 && s_selPerformFeedback != 0;
    }

    [ExcludeFromCodeCoverage]
    private static bool TriggerNative(nint pattern)
    {
        if (!EnsureSelectorsResolved())
        {
            return false;
        }

        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint performer = ObjCRuntime.MsgSend_IntPtr(s_managerClass, s_selDefaultPerformer);
            if (performer == 0)
            {
                return false;
            }

            ObjCRuntime.MsgSend_Void_Nint_Nuint(
                performer,
                s_selPerformFeedback,
                pattern,
                NsHapticFeedbackPerformanceTimeDefault);
            return true;
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }
}
