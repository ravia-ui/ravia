using System.Diagnostics.CodeAnalysis;

namespace Ravia.Host.MacOS;

/// <summary>
/// Native macOS <c>NSAlert</c> implementation of <see cref="IRendererFailureReporter"/> (<c>M14</c> <c>D7b</c>).
/// Always logs a structured summary to <see cref="Console.Error"/> and presents a critical modal alert only
/// on interactive macOS GUI sessions running on the AppKit main thread when dialogs are not suppressed.
/// </summary>
public sealed class MacOsRendererFailureDialog : IRendererFailureReporter
{
    private const ulong NsAlertStyleCritical = 2UL;
    private const nint NsApplicationActivationPolicyRegular = 0;

    private MacOsRendererFailureDialog()
    {
    }

    /// <summary>Singleton macOS native failure dialog reporter.</summary>
    public static MacOsRendererFailureDialog Instance { get; } = new();

    /// <inheritdoc />
    [ExcludeFromCodeCoverage]
    public void ReportTerminalFailure(
        in RaviaRendererFailureInfo failure,
        ReadOnlySpan<RaviaRendererAttemptRecord> attempts,
        bool isInteractiveSession)
    {
        RaviaRendererFailureMessage message = RaviaRendererFailureFormatter.Format(in failure, attempts);
        Console.Error.WriteLine(message.ConsoleSummary);

        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        string? suppressEnv = Environment.GetEnvironmentVariable(
            RaviaRendererFailureFormatter.SuppressDialogEnvironmentVariable);
        if (RaviaRendererFailureFormatter.ShouldSuppressNativeDialog(
            isInteractiveSession,
            smokeCheckMode: false,
            suppressEnv))
        {
            return;
        }

        if (!MacOsWindowBackend.IsGuiSessionAvailable())
        {
            return;
        }

        ObjCRuntime.EnsureFrameworksLoaded();
        if (!IsOnNativeMainThread())
        {
            return;
        }

        ShowNativeCriticalAlert(in message);
    }

    [ExcludeFromCodeCoverage]
    private static bool IsOnNativeMainThread()
    {
        nint nsThreadClass = ObjCRuntime.GetClass("NSThread");
        if (nsThreadClass == 0)
        {
            return false;
        }

        return ObjCRuntime.MsgSend_Bool(nsThreadClass, ObjCRuntime.RegisterSelector("isMainThread"));
    }

    [ExcludeFromCodeCoverage]
    private static void ShowNativeCriticalAlert(in RaviaRendererFailureMessage message)
    {
        nint pool = ObjCRuntime.AutoreleasePoolPush();
        try
        {
            nint nsAppClass = ObjCRuntime.GetClass("NSApplication");
            nint nsApp = nsAppClass != 0
                ? ObjCRuntime.MsgSend_IntPtr(nsAppClass, ObjCRuntime.RegisterSelector("sharedApplication"))
                : 0;
            if (nsApp == 0)
            {
                return;
            }

            _ = ObjCRuntime.MsgSend_Bool_Nint(
                nsApp,
                ObjCRuntime.RegisterSelector("setActivationPolicy:"),
                NsApplicationActivationPolicyRegular);

            MacOsWindowBackend.EnsureAppFinishedLaunching(nsApp);

            nint nsAlertClass = ObjCRuntime.GetClass("NSAlert");
            if (nsAlertClass == 0)
            {
                return;
            }

            nint allocAlert = ObjCRuntime.MsgSend_IntPtr(nsAlertClass, ObjCRuntime.RegisterSelector("alloc"));
            if (allocAlert == 0)
            {
                return;
            }

            nint alert = ObjCRuntime.MsgSend_IntPtr(allocAlert, ObjCRuntime.RegisterSelector("init"));
            if (alert == 0)
            {
                return;
            }

            try
            {
                ObjCRuntime.MsgSend_Void_Ulong(
                    alert,
                    ObjCRuntime.RegisterSelector("setAlertStyle:"),
                    NsAlertStyleCritical);

                nint titleStr = ObjCRuntime.CreateNSString(message.Title);
                if (titleStr != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(
                        alert,
                        ObjCRuntime.RegisterSelector("setMessageText:"),
                        titleStr);
                }

                string body = $"{message.InformativeText}\n\n{message.Remediation}";
                nint bodyStr = ObjCRuntime.CreateNSString(body);
                if (bodyStr != 0)
                {
                    ObjCRuntime.MsgSend_Void_IntPtr(
                        alert,
                        ObjCRuntime.RegisterSelector("setInformativeText:"),
                        bodyStr);
                }

                nint quitTitle = ObjCRuntime.CreateNSString("Quit");
                if (quitTitle != 0)
                {
                    _ = ObjCRuntime.MsgSend_IntPtr_IntPtr(
                        alert,
                        ObjCRuntime.RegisterSelector("addButtonWithTitle:"),
                        quitTitle);
                }

                ObjCRuntime.MsgSend_Void_Bool(
                    nsApp,
                    ObjCRuntime.RegisterSelector("activateIgnoringOtherApps:"),
                    true);
                _ = ObjCRuntime.MsgSend_Nint(alert, ObjCRuntime.RegisterSelector("runModal"));
            }
            finally
            {
                ObjCRuntime.MsgSend_Void(alert, ObjCRuntime.RegisterSelector("release"));
            }
        }
        finally
        {
            ObjCRuntime.AutoreleasePoolPop(pool);
        }
    }
}
