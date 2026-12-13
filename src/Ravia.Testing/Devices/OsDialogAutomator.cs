using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Ravia.Testing.Devices;

/// <summary>
/// Cross-platform native OS permission-dialog automation helper supporting Android (<c>adb shell pm</c> &amp;
/// live <c>uiautomator</c> XML bounds tapping) and iOS (<c>xcrun simctl privacy</c> &amp; live <c>XCUITest</c>
/// <c>xcodebuild test-without-building -xctestrun</c>) with zero dependency on <c>Ravia.Diagnostics</c>.
/// </summary>
public sealed class OsDialogAutomator : IOsDialogHelper
{
    private static readonly IOsDialogCommandRunner DefaultCommandRunner = new ProcessOsDialogCommandRunner();

    private static readonly string[] AndroidAllowIds =
    [
        "com.android.permissioncontroller:id/permission_allow_button",
        "com.android.permissioncontroller:id/permission_allow_foreground_only_button",
        "com.android.permissioncontroller:id/permission_allow_all_button",
        "com.android.packageinstaller:id/permission_allow_button",
        "android:id/button1",
    ];

    private static readonly string[] AndroidWhileUsingIds =
    [
        "com.android.permissioncontroller:id/permission_allow_foreground_only_button",
        "com.android.permissioncontroller:id/permission_allow_button",
        "android:id/button1",
    ];

    private static readonly string[] AndroidAllowOnceIds =
    [
        "com.android.permissioncontroller:id/permission_allow_one_time_button",
        "com.android.permissioncontroller:id/permission_allow_button",
        "android:id/button1",
    ];

    private static readonly string[] AndroidDenyIds =
    [
        "com.android.permissioncontroller:id/permission_deny_button",
        "com.android.permissioncontroller:id/permission_deny_and_dont_ask_again_button",
        "com.android.packageinstaller:id/permission_deny_button",
        "android:id/button2",
    ];

    private static readonly string[] AndroidAllowLabels =
    [
        "Allow",
        "Allow all",
        "While using the app",
        "OK",
        "Continue",
    ];

    private static readonly string[] AndroidWhileUsingLabels =
    [
        "While using the app",
        "Allow only while using the app",
        "Allow",
    ];

    private static readonly string[] AndroidAllowOnceLabels =
    [
        "Only this time",
        "Allow once",
        "Allow",
    ];

    private static readonly string[] AndroidDenyLabels =
    [
        "Don't allow",
        "Don’t allow",
        "Deny",
        "Block",
        "No thanks",
    ];

    private static readonly string[] AndroidDismissLabels =
    [
        "Cancel",
        "Dismiss",
        "Close",
        "Not now",
        "Later",
    ];

    private readonly IOsDialogCommandRunner _runner;

    /// <summary>Creates an <see cref="OsDialogAutomator"/> using <paramref name="runner"/> (or the default OS process runner).</summary>
    public OsDialogAutomator(IOsDialogCommandRunner? runner = null)
    {
        _runner = runner ?? DefaultCommandRunner;
    }

    /// <summary>
    /// Validates an identifier passed to <c>adb</c>, <c>xcrun simctl</c>, or <c>xcodebuild</c>,
    /// rejecting empty values, whitespace, shell metacharacters, and leading <c>'-'</c> flag injection.
    /// </summary>
    public static void ValidateSafeIdentifier(string? value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"Parameter '{paramName}' must not be empty.", paramName);
        }

        if (value[0] == '-')
        {
            throw new ArgumentException($"Parameter '{paramName}' must not start with '-' (option injection rejected).", paramName);
        }

        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            bool ok = (c is >= 'a' and <= 'z') ||
                      (c is >= 'A' and <= 'Z') ||
                      (c is >= '0' and <= '9') ||
                      c is '.' or '_' or '-' or ':' or '/';
            if (!ok)
            {
                throw new ArgumentException(
                    $"Parameter '{paramName}' contains unsafe character '{c}'.",
                    paramName);
            }
        }
    }

    /// <inheritdoc />
    public Task<OsDialogResult> HandlePermissionDialogAsync(OsDialogRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.DeviceId is not null)
        {
            ValidateSafeIdentifier(request.DeviceId, nameof(request.DeviceId));
        }

        if (request.AppIdentifier is not null)
        {
            ValidateSafeIdentifier(request.AppIdentifier, nameof(request.AppIdentifier));
        }

        if (request.PermissionOrService is not null)
        {
            ValidateSafeIdentifier(request.PermissionOrService, nameof(request.PermissionOrService));
        }

        if (request.XcTestRunPath is not null)
        {
            if (string.IsNullOrWhiteSpace(request.XcTestRunPath) || request.XcTestRunPath.TrimStart().StartsWith('-'))
            {
                throw new ArgumentException("XcTestRunPath must be a valid non-flag file path.", nameof(request.XcTestRunPath));
            }
        }

        return request.Platform == OsDialogPlatform.Android
            ? HandleAndroidAsync(request, ct)
            : HandleIosAsync(request, ct);
    }

    /// <summary>
    /// Parses an Android <c>uiautomator</c> XML hierarchy and resolves the matching dialog button label
    /// and tap center coordinates <c>(centerX, centerY)</c>.
    /// </summary>
    public static bool TryFindAndroidDialogButton(
        string rawUiAutomatorOutput,
        OsDialogAction action,
        string? explicitLabel,
        out string matchedLabel,
        out int centerX,
        out int centerY)
    {
        matchedLabel = string.Empty;
        centerX = 0;
        centerY = 0;

        string? xml = ExtractXmlPayload(rawUiAutomatorOutput);
        if (string.IsNullOrEmpty(xml))
        {
            return false;
        }

        XDocument doc;
        try
        {
            doc = XDocument.Parse(xml, LoadOptions.None);
        }
        catch (XmlException)
        {
            return false;
        }

        var nodes = doc.Descendants("node").ToList();

        // 1. Explicit button label match takes highest precedence:
        //    clickable/Button exact -> clickable/Button substring -> any exact -> any substring,
        //    so a non-clickable dialog title TextView ("Allow Demo to access...") never beats the Allow button.
        if (!string.IsNullOrWhiteSpace(explicitLabel))
        {
            string wanted = explicitLabel.Trim();
            if (TryMatchNodesByLabel(nodes, wanted, requireClickableOrButton: true, exactOnly: true, out matchedLabel, out centerX, out centerY) ||
                TryMatchNodesByLabel(nodes, wanted, requireClickableOrButton: true, exactOnly: false, out matchedLabel, out centerX, out centerY) ||
                TryMatchNodesByLabel(nodes, wanted, requireClickableOrButton: false, exactOnly: true, out matchedLabel, out centerX, out centerY) ||
                TryMatchNodesByLabel(nodes, wanted, requireClickableOrButton: false, exactOnly: false, out matchedLabel, out centerX, out centerY))
            {
                return true;
            }

            return false;
        }

        // 2. Match known Android permission-controller resource IDs first.
        string[] candidateIds = action switch
        {
            OsDialogAction.WhileUsing => AndroidWhileUsingIds,
            OsDialogAction.AllowOnce => AndroidAllowOnceIds,
            OsDialogAction.Deny => AndroidDenyIds,
            OsDialogAction.Dismiss => Array.Empty<string>(),
            _ => AndroidAllowIds,
        };

        for (int i = 0; i < candidateIds.Length; i++)
        {
            string id = candidateIds[i];
            foreach (XElement node in nodes)
            {
                string resId = (string?)node.Attribute("resource-id") ?? string.Empty;
                if (string.Equals(resId, id, StringComparison.OrdinalIgnoreCase) &&
                    TryParseBoundsCenter((string?)node.Attribute("bounds"), out centerX, out centerY))
                {
                    string text = (string?)node.Attribute("text") ?? string.Empty;
                    string desc = (string?)node.Attribute("content-desc") ?? string.Empty;
                    matchedLabel = !string.IsNullOrWhiteSpace(text) ? text : !string.IsNullOrWhiteSpace(desc) ? desc : resId;
                    return true;
                }
            }
        }

        // 3. Fallback to standard localized/English button labels (preferring clickable/Button nodes first).
        string[] candidateLabels = action switch
        {
            OsDialogAction.WhileUsing => AndroidWhileUsingLabels,
            OsDialogAction.AllowOnce => AndroidAllowOnceLabels,
            OsDialogAction.Deny => AndroidDenyLabels,
            OsDialogAction.Dismiss => AndroidDismissLabels,
            _ => AndroidAllowLabels,
        };

        for (int pass = 0; pass < 2; pass++)
        {
            bool requireClickable = pass == 0;
            for (int i = 0; i < candidateLabels.Length; i++)
            {
                if (TryMatchNodesByLabel(nodes, candidateLabels[i], requireClickable, exactOnly: true, out matchedLabel, out centerX, out centerY))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Parses an Android <c>bounds="[x1,y1][x2,y2]"</c> attribute into its integer center coordinates.</summary>
    public static bool TryParseBoundsCenter(string? bounds, out int centerX, out int centerY)
    {
        centerX = 0;
        centerY = 0;
        if (string.IsNullOrWhiteSpace(bounds))
        {
            return false;
        }

        ReadOnlySpan<char> span = bounds.AsSpan().Trim();
        if (span.Length < 10 || span[0] != '[' || span[^1] != ']')
        {
            return false;
        }

        int mid = span.IndexOf("][", StringComparison.Ordinal);
        if (mid <= 1 || mid + 2 >= span.Length - 1)
        {
            return false;
        }

        ReadOnlySpan<char> first = span[1..mid];
        ReadOnlySpan<char> second = span[(mid + 2)..^1];
        if (!TryParsePair(first, out int x1, out int y1) ||
            !TryParsePair(second, out int x2, out int y2))
        {
            return false;
        }

        if (x2 <= x1 || y2 <= y1)
        {
            return false;
        }

        centerX = (x1 + x2) / 2;
        centerY = (y1 + y2) / 2;
        return true;
    }

    private async Task<OsDialogResult> HandleAndroidAsync(OsDialogRequest request, CancellationToken ct)
    {
        // Fast deterministic path: adb shell pm grant|revoke when package + permission are supplied.
        if (!string.IsNullOrWhiteSpace(request.AppIdentifier) &&
            !string.IsNullOrWhiteSpace(request.PermissionOrService) &&
            request.Action != OsDialogAction.Dismiss)
        {
            string pmVerb = request.Action == OsDialogAction.Deny ? "revoke" : "grant";
            List<string> pmArgs = BuildAdbPrefix(request.DeviceId);
            pmArgs.AddRange(["shell", "pm", pmVerb, request.AppIdentifier, request.PermissionOrService]);
            OsDialogCommandOutput pmRes = await _runner.RunAsync("adb", pmArgs, null, ct).ConfigureAwait(false);
            string cmdSummary = "adb " + string.Join(' ', pmArgs);
            return new OsDialogResult
            {
                Handled = pmRes.ExitCode == 0,
                Platform = OsDialogPlatform.Android,
                Action = request.Action,
                Strategy = pmVerb == "grant" ? "adb-pm-grant" : "adb-pm-revoke",
                MatchedButtonLabel = request.PermissionOrService,
                DiagnosticMessage = pmRes.ExitCode == 0 ? null : FirstNonEmpty(pmRes.StdErr, pmRes.StdOut, "adb pm command failed."),
                ExecutedCommand = cmdSummary,
            };
        }

        // Live UI hierarchy dump via uiautomator (/dev/tty first, /sdcard fallback).
        string dumpXml = await DumpAndroidUiHierarchyAsync(request.DeviceId, ct).ConfigureAwait(false);
        if (TryFindAndroidDialogButton(dumpXml, request.Action, request.ButtonLabel, out string label, out int tapX, out int tapY))
        {
            List<string> tapArgs = BuildAdbPrefix(request.DeviceId);
            tapArgs.AddRange([
                "shell",
                "input",
                "tap",
                tapX.ToString(CultureInfo.InvariantCulture),
                tapY.ToString(CultureInfo.InvariantCulture),
            ]);
            OsDialogCommandOutput tapRes = await _runner.RunAsync("adb", tapArgs, null, ct).ConfigureAwait(false);
            return new OsDialogResult
            {
                Handled = tapRes.ExitCode == 0,
                Platform = OsDialogPlatform.Android,
                Action = request.Action,
                Strategy = "uiautomator-tap",
                MatchedButtonLabel = label,
                TapX = tapX,
                TapY = tapY,
                DiagnosticMessage = tapRes.ExitCode == 0 ? null : FirstNonEmpty(tapRes.StdErr, tapRes.StdOut, "adb input tap failed."),
                ExecutedCommand = "adb " + string.Join(' ', tapArgs),
            };
        }

        if (request.Action == OsDialogAction.Dismiss && string.IsNullOrWhiteSpace(request.ButtonLabel))
        {
            List<string> backArgs = BuildAdbPrefix(request.DeviceId);
            backArgs.AddRange(["shell", "input", "keyevent", "4"]);
            OsDialogCommandOutput backRes = await _runner.RunAsync("adb", backArgs, null, ct).ConfigureAwait(false);
            return new OsDialogResult
            {
                Handled = backRes.ExitCode == 0,
                Platform = OsDialogPlatform.Android,
                Action = request.Action,
                Strategy = "adb-keyevent-back",
                MatchedButtonLabel = "KEYCODE_BACK",
                DiagnosticMessage = backRes.ExitCode == 0 ? null : FirstNonEmpty(backRes.StdErr, backRes.StdOut, "adb keyevent back failed."),
                ExecutedCommand = "adb " + string.Join(' ', backArgs),
            };
        }

        return new OsDialogResult
        {
            Handled = false,
            Platform = OsDialogPlatform.Android,
            Action = request.Action,
            Strategy = "uiautomator-not-found",
            DiagnosticMessage = string.IsNullOrWhiteSpace(dumpXml)
                ? "uiautomator returned no XML hierarchy. Ensure adb is connected to an unlocked device/emulator."
                : "No matching permission-dialog button was found in the active Android UI hierarchy.",
        };
    }

    private async Task<string> DumpAndroidUiHierarchyAsync(string? deviceId, CancellationToken ct)
    {
        List<string> ttyArgs = BuildAdbPrefix(deviceId);
        ttyArgs.AddRange(["shell", "uiautomator", "dump", "/dev/tty"]);
        OsDialogCommandOutput ttyRes = await _runner.RunAsync("adb", ttyArgs, null, ct).ConfigureAwait(false);
        if (ttyRes.ExitCode == 0 && !string.IsNullOrEmpty(ExtractXmlPayload(ttyRes.StdOut)))
        {
            return ttyRes.StdOut;
        }

        const string remotePath = "/sdcard/ravia_uidump.xml";
        List<string> dumpArgs = BuildAdbPrefix(deviceId);
        dumpArgs.AddRange(["shell", "uiautomator", "dump", remotePath]);
        OsDialogCommandOutput dumpRes = await _runner.RunAsync("adb", dumpArgs, null, ct).ConfigureAwait(false);
        if (dumpRes.ExitCode != 0)
        {
            return string.Empty;
        }

        List<string> catArgs = BuildAdbPrefix(deviceId);
        catArgs.AddRange(["shell", "cat", remotePath]);
        OsDialogCommandOutput catRes = await _runner.RunAsync("adb", catArgs, null, ct).ConfigureAwait(false);

        List<string> rmArgs = BuildAdbPrefix(deviceId);
        rmArgs.AddRange(["shell", "rm", "-f", remotePath]);
        _ = await _runner.RunAsync("adb", rmArgs, null, ct).ConfigureAwait(false);

        return catRes.ExitCode == 0 ? catRes.StdOut : string.Empty;
    }

    private async Task<OsDialogResult> HandleIosAsync(OsDialogRequest request, CancellationToken ct)
    {
        string targetDevice = string.IsNullOrWhiteSpace(request.DeviceId) ? "booted" : request.DeviceId;

        // Fast deterministic path: xcrun simctl privacy grant|revoke|reset <service> <bundleId>.
        if (!string.IsNullOrWhiteSpace(request.AppIdentifier) &&
            !string.IsNullOrWhiteSpace(request.PermissionOrService))
        {
            string verb = request.Action switch
            {
                OsDialogAction.Deny => "revoke",
                OsDialogAction.Dismiss => "reset",
                _ => "grant",
            };
            string[] args = ["simctl", "privacy", targetDevice, verb, request.PermissionOrService, request.AppIdentifier];
            OsDialogCommandOutput res = await _runner.RunAsync("xcrun", args, null, ct).ConfigureAwait(false);
            return new OsDialogResult
            {
                Handled = res.ExitCode == 0,
                Platform = OsDialogPlatform.Ios,
                Action = request.Action,
                Strategy = "simctl-privacy-" + verb,
                MatchedButtonLabel = request.PermissionOrService,
                DiagnosticMessage = res.ExitCode == 0 ? null : FirstNonEmpty(res.StdErr, res.StdOut, "xcrun simctl privacy failed."),
                ExecutedCommand = "xcrun " + string.Join(' ', args),
            };
        }

        // Live SpringBoard alert automation via prebuilt XCUITest .xctestrun bundle.
        if (!string.IsNullOrWhiteSpace(request.XcTestRunPath))
        {
            string[] args =
            [
                "test-without-building",
                "-xctestrun",
                request.XcTestRunPath,
                "-destination",
                "id=" + targetDevice,
            ];
            var env = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["TEST_RUNNER_RAVIA_DIALOG_ACTION"] = request.Action.ToString(),
            };
            if (!string.IsNullOrWhiteSpace(request.ButtonLabel))
            {
                env["TEST_RUNNER_RAVIA_DIALOG_LABEL"] = request.ButtonLabel;
            }

            OsDialogCommandOutput res = await _runner.RunAsync("xcodebuild", args, env, ct).ConfigureAwait(false);
            return new OsDialogResult
            {
                Handled = res.ExitCode == 0,
                Platform = OsDialogPlatform.Ios,
                Action = request.Action,
                Strategy = "xcuitest-springboard",
                MatchedButtonLabel = request.ButtonLabel ?? request.Action.ToString(),
                DiagnosticMessage = res.ExitCode == 0 ? null : FirstNonEmpty(res.StdErr, res.StdOut, "xcodebuild XCUITest failed."),
                ExecutedCommand = "xcodebuild " + string.Join(' ', args),
            };
        }

        return new OsDialogResult
        {
            Handled = false,
            Platform = OsDialogPlatform.Ios,
            Action = request.Action,
            Strategy = "ios-unconfigured",
            DiagnosticMessage =
                "For iOS Simulator permissions pass --bundle <bundleId> and --service <service> (uses 'xcrun simctl privacy'), " +
                "or pass --xctestrun <path> to drive live SpringBoard alerts via XCUITest.",
        };
    }

    private static List<string> BuildAdbPrefix(string? deviceId)
    {
        var args = new List<string>(8);
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            args.Add("-s");
            args.Add(deviceId);
        }

        return args;
    }

    private static string? ExtractXmlPayload(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        int xmlStart = raw.IndexOf("<?xml", StringComparison.OrdinalIgnoreCase);
        if (xmlStart < 0)
        {
            xmlStart = raw.IndexOf("<hierarchy", StringComparison.OrdinalIgnoreCase);
        }

        if (xmlStart < 0)
        {
            return null;
        }

        int endTag = raw.LastIndexOf("</hierarchy>", StringComparison.OrdinalIgnoreCase);
        if (endTag < xmlStart)
        {
            return raw[xmlStart..].Trim();
        }

        return raw[xmlStart..(endTag + "</hierarchy>".Length)];
    }

    private static bool TryMatchNodesByLabel(
        List<XElement> nodes,
        string wanted,
        bool requireClickableOrButton,
        bool exactOnly,
        out string matchedLabel,
        out int centerX,
        out int centerY)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            XElement node = nodes[i];
            if (requireClickableOrButton && !IsClickableOrButton(node))
            {
                continue;
            }

            string text = (string?)node.Attribute("text") ?? string.Empty;
            string desc = (string?)node.Attribute("content-desc") ?? string.Empty;
            bool matched = exactOnly
                ? MatchesExactLabel(text, wanted) || MatchesExactLabel(desc, wanted)
                : MatchesLabel(text, wanted) || MatchesLabel(desc, wanted);
            if (matched && TryParseBoundsCenter((string?)node.Attribute("bounds"), out centerX, out centerY))
            {
                matchedLabel = !string.IsNullOrWhiteSpace(text) ? text : desc;
                return true;
            }
        }

        matchedLabel = string.Empty;
        centerX = 0;
        centerY = 0;
        return false;
    }

    private static bool IsClickableOrButton(XElement node)
    {
        string clickable = (string?)node.Attribute("clickable") ?? string.Empty;
        if (string.Equals(clickable, "true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string cls = (string?)node.Attribute("class") ?? string.Empty;
        return cls.EndsWith("Button", StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesExactLabel(string candidate, string wanted) =>
        !string.IsNullOrWhiteSpace(candidate) &&
        string.Equals(candidate.Trim(), wanted, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesLabel(string candidate, string wanted)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        return string.Equals(candidate.Trim(), wanted, StringComparison.OrdinalIgnoreCase) ||
               candidate.Contains(wanted, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParsePair(ReadOnlySpan<char> pair, out int a, out int b)
    {
        a = 0;
        b = 0;
        int comma = pair.IndexOf(',');
        if (comma <= 0 || comma >= pair.Length - 1)
        {
            return false;
        }

        return int.TryParse(pair[..comma], NumberStyles.Integer, CultureInfo.InvariantCulture, out a) &&
               int.TryParse(pair[(comma + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out b);
    }

    private static string FirstNonEmpty(string? a, string? b, string fallback) =>
        !string.IsNullOrWhiteSpace(a) ? a.Trim() : !string.IsNullOrWhiteSpace(b) ? b.Trim() : fallback;

    internal sealed class ProcessOsDialogCommandRunner : IOsDialogCommandRunner
    {
        public async Task<OsDialogCommandOutput> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string>? environmentVariables = null,
            CancellationToken ct = default)
        {
            var psi = new ProcessStartInfo(fileName)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            for (int i = 0; i < arguments.Count; i++)
            {
                psi.ArgumentList.Add(arguments[i]);
            }

            if (environmentVariables is not null)
            {
                foreach (KeyValuePair<string, string> kvp in environmentVariables)
                {
                    psi.Environment[kvp.Key] = kvp.Value;
                }
            }

            try
            {
                using var proc = Process.Start(psi);
                if (proc is null)
                {
                    return new OsDialogCommandOutput(127, string.Empty, $"Failed to start '{fileName}'.");
                }

                Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
                Task<string> stderrTask = proc.StandardError.ReadToEndAsync(ct);
                try
                {
                    await proc.WaitForExitAsync(ct).ConfigureAwait(false);
                    return new OsDialogCommandOutput(
                        proc.ExitCode,
                        await stdoutTask.ConfigureAwait(false),
                        await stderrTask.ConfigureAwait(false));
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    try
                    {
                        proc.Kill(entireProcessTree: true);
                    }
                    catch
                    {
                        // Process may have already exited.
                    }

                    try
                    {
                        _ = proc.WaitForExit(1000);
                    }
                    catch
                    {
                        // Ignore teardown race.
                    }

                    ObserveTaskSilently(stdoutTask);
                    ObserveTaskSilently(stderrTask);
                    throw;
                }
            }
            catch (Win32Exception ex)
            {
                return new OsDialogCommandOutput(127, string.Empty, ex.Message);
            }
        }

        private static void ObserveTaskSilently(Task task)
        {
            if (task.IsFaulted)
            {
                _ = task.Exception;
                return;
            }

            if (!task.IsCompleted)
            {
                _ = task.ContinueWith(
                    static t => _ = t.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
    }
}
