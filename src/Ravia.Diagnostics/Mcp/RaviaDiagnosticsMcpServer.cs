using System.Globalization;
using System.Text;
using System.Text.Json;
using Ravia.Testing;

namespace Ravia.Diagnostics.Mcp;

/// <summary>
/// Options configuring <see cref="RaviaDiagnosticsMcpServer"/>.
/// </summary>
public sealed class RaviaMcpServerOptions
{
    /// <summary>Target <c>Ravia.Diagnostics</c> WebSocket endpoint (defaults to <c>ws://127.0.0.1:5921/</c>).</summary>
    public Uri DiagnosticsEndpoint { get; init; } = new("ws://127.0.0.1:5921/");

    /// <summary>Optional bearer token passed when connecting to <see cref="DiagnosticsEndpoint"/>.</summary>
    public string? AuthToken { get; init; }
}

/// <summary>
/// BOM-free, compact JSON-RPC 2.0 Model Context Protocol (MCP) server bridging AI coding agents
/// (Claude Code, Cursor, VS Code, Gemini CLI) to a live <see cref="RaviaDiagnosticsAgent"/> over
/// <c>ws://127.0.0.1:5921</c> (ready for stdio hosting and <c>M4d.2</c>'s <c>ravia mcp</c> CLI subcommand).
/// </summary>
public static class RaviaDiagnosticsMcpServer
{
    private const string DefaultMcpProtocolVersion = "2024-11-05";
    private const string ServerName = "ravia-diagnostics-mcp";
    private const string ServerVersion = "0.4.1";
    private const int MaxMcpMessageBytes = 4 * 1024 * 1024;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly McpToolDefinition[] ToolDefinitions = BuildToolDefinitions();

    /// <summary>Runs the MCP server over standard input and standard output until EOF or cancellation.</summary>
    public static Task<int> RunStdioAsync(
        RaviaMcpServerOptions? options = null,
        CancellationToken ct = default) =>
        RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), options, ct);

    /// <summary>
    /// Runs the MCP server over arbitrary <paramref name="input"/> and <paramref name="output"/> streams,
    /// auto-detecting newline-delimited JSON-RPC (<c>\r?\n</c>) and <c>Content-Length:</c> framing with zero UTF-8 BOM.
    /// </summary>
    public static async Task<int> RunAsync(
        Stream input,
        Stream output,
        RaviaMcpServerOptions? options = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        RaviaMcpServerOptions effective = options ?? new RaviaMcpServerOptions();

        RaviaRemoteDriver? cachedDriver = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                (byte[]? msgBytes, bool useContentLength) = await ReadNextMessageAsync(input, ct).ConfigureAwait(false);
                if (msgBytes is null)
                {
                    break;
                }

                if (msgBytes.Length == 0)
                {
                    continue;
                }

                byte[]? replyBytes = await HandleMcpMessageAsync(
                    msgBytes,
                    effective,
                    async innerCt =>
                    {
                        if (cachedDriver is null)
                        {
                            cachedDriver = await RaviaRemoteDriver.ConnectAsync(
                                new RaviaRemoteDriverOptions
                                {
                                    Endpoint = effective.DiagnosticsEndpoint,
                                    AuthToken = effective.AuthToken,
                                },
                                innerCt).ConfigureAwait(false);
                        }

                        return cachedDriver;
                    },
                    () =>
                    {
                        RaviaRemoteDriver? stale = cachedDriver;
                        cachedDriver = null;
                        if (stale is not null)
                        {
                            _ = stale.DisposeAsync();
                        }
                    },
                    ct).ConfigureAwait(false);

                if (replyBytes is not null)
                {
                    await WriteMessageAsync(output, replyBytes, useContentLength, ct).ConfigureAwait(false);
                }
            }

            return 0;
        }
        finally
        {
            if (cachedDriver is not null)
            {
                await cachedDriver.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task<byte[]?> HandleMcpMessageAsync(
        byte[] utf8Message,
        RaviaMcpServerOptions options,
        Func<CancellationToken, Task<RaviaRemoteDriver>> getDriverAsync,
        Action invalidateDriver,
        CancellationToken ct)
    {
        JsonRpcRequestEnvelope? req;
        try
        {
            req = JsonSerializer.Deserialize(utf8Message, RaviaDiagnosticsJsonContext.Default.JsonRpcRequestEnvelope);
        }
        catch (JsonException ex)
        {
            return SerializeError(null, DiagnosticsRpcErrorCodes.ParseError, "Invalid JSON: " + ex.Message);
        }

        if (req is null || string.IsNullOrWhiteSpace(req.Method))
        {
            return SerializeError(req?.Id, DiagnosticsRpcErrorCodes.InvalidRequest, "Missing JSON-RPC 'method'.");
        }

        // Notifications (such as "notifications/initialized" or "notifications/cancelled") MUST NOT emit a response.
        if (req.Id is null)
        {
            return null;
        }

        try
        {
            switch (req.Method)
            {
                case "initialize":
                    {
                        var initRes = new McpInitializeResult(
                            DefaultMcpProtocolVersion,
                            new McpServerCapabilities(new McpToolsCapability(ListChanged: false)),
                            new McpImplementationInfo(ServerName, ServerVersion));
                        return SerializeSuccess(req.Id, initRes, RaviaDiagnosticsJsonContext.Default.McpInitializeResult);
                    }

                case "ping":
                    return SerializeSuccess(req.Id, new RpcAckResult(), RaviaDiagnosticsJsonContext.Default.RpcAckResult);

                case "tools/list":
                    {
                        var listRes = new McpToolsListResult(ToolDefinitions);
                        return SerializeSuccess(req.Id, listRes, RaviaDiagnosticsJsonContext.Default.McpToolsListResult);
                    }

                case "tools/call":
                    {
                        if (req.Params is not { ValueKind: JsonValueKind.Object } paramObj)
                        {
                            return SerializeError(req.Id, DiagnosticsRpcErrorCodes.InvalidParams, "Missing 'params' object for tools/call.");
                        }

                        McpCallToolParams? call = JsonSerializer.Deserialize(paramObj, RaviaDiagnosticsJsonContext.Default.McpCallToolParams);
                        if (call is null || string.IsNullOrWhiteSpace(call.Name))
                        {
                            return SerializeError(req.Id, DiagnosticsRpcErrorCodes.InvalidParams, "Missing tool 'name'.");
                        }

                        McpCallToolResult toolRes = await InvokeToolAsync(
                            call.Name,
                            call.Arguments,
                            options,
                            getDriverAsync,
                            invalidateDriver,
                            ct).ConfigureAwait(false);
                        return SerializeSuccess(req.Id, toolRes, RaviaDiagnosticsJsonContext.Default.McpCallToolResult);
                    }

                default:
                    return SerializeError(req.Id, DiagnosticsRpcErrorCodes.MethodNotFound, $"Unknown MCP method '{req.Method}'.");
            }
        }
        catch (Exception ex)
        {
            return SerializeError(req.Id, DiagnosticsRpcErrorCodes.InternalError, ex.Message);
        }
    }

    private static async Task<McpCallToolResult> InvokeToolAsync(
        string toolName,
        JsonElement? args,
        RaviaMcpServerOptions options,
        Func<CancellationToken, Task<RaviaRemoteDriver>> getDriverAsync,
        Action invalidateDriver,
        CancellationToken ct)
    {
        if (string.Equals(toolName, "export_e2e_test", StringComparison.Ordinal))
        {
            McpExportE2eArgs exportArgs = args is { ValueKind: JsonValueKind.Object } expEl
                ? JsonSerializer.Deserialize(expEl, RaviaDiagnosticsJsonContext.Default.McpExportE2eArgs) ?? new McpExportE2eArgs()
                : new McpExportE2eArgs();
            string csharpSource = GenerateCSharpE2eTest(exportArgs, options.DiagnosticsEndpoint);
            return TextResult(csharpSource);
        }

        try
        {
            RaviaRemoteDriver driver = await getDriverAsync(ct).ConfigureAwait(false);
            return await InvokeLiveDriverToolAsync(toolName, args, driver, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or System.Net.WebSockets.WebSocketException or ObjectDisposedException)
        {
            invalidateDriver();
            return ErrorToolResult($"Connection to Ravia.Diagnostics ({options.DiagnosticsEndpoint}) failed: {ex.Message}");
        }
        catch (Exception ex)
        {
            return ErrorToolResult(ex.Message);
        }
    }

    private static async Task<McpCallToolResult> InvokeLiveDriverToolAsync(
        string toolName,
        JsonElement? args,
        RaviaRemoteDriver driver,
        CancellationToken ct)
    {
        switch (toolName)
        {
            case "screenshot":
                {
                    byte[] png = await driver.CapturePngAsync(ct).ConfigureAwait(false);
                    RgbaImage decoded = PngCodec.Decode(png);
                    return new McpCallToolResult([
                        new McpContentBlock("image", Data: Convert.ToBase64String(png), MimeType: "image/png"),
                    new McpContentBlock("text", Text: $"Captured {decoded.Width}x{decoded.Height} px PNG ({png.Length} bytes).")
                    ]);
                }

            case "inspect_tree":
                {
                    UiTreeSnapshot tree = await driver.GetTreeAsync(ct).ConfigureAwait(false);
                    string json = JsonSerializer.Serialize(tree, RaviaDiagnosticsJsonContext.Default.UiTreeSnapshot);
                    return TextResult(json);
                }

            case "inspect_element":
                {
                    McpInspectElementArgs a = args is { ValueKind: JsonValueKind.Object } el
                        ? JsonSerializer.Deserialize(el, RaviaDiagnosticsJsonContext.Default.McpInspectElementArgs) ?? new McpInspectElementArgs()
                        : new McpInspectElementArgs();
                    UiTarget target = BuildTargetFromArgs(a.Key, a.Text, a.AriaLabel, a.NodeIndex, a.X, a.Y);
                    DiagnosticsElementInspection? info = await driver.InspectElementAsync(target, ct).ConfigureAwait(false);
                    if (info is null)
                    {
                        return ErrorToolResult($"Element matching {target.Describe()} was not found.");
                    }

                    string json = JsonSerializer.Serialize(info, RaviaDiagnosticsJsonContext.Default.DiagnosticsElementInspection);
                    return TextResult(json);
                }

            case "tweak_style":
                {
                    McpTweakStyleArgs a = args is { ValueKind: JsonValueKind.Object } el
                        ? JsonSerializer.Deserialize(el, RaviaDiagnosticsJsonContext.Default.McpTweakStyleArgs) ?? new McpTweakStyleArgs()
                        : new McpTweakStyleArgs();
                    if (a.ResetAll)
                    {
                        int cleared = await driver.ClearStyleOverridesAsync(ct).ConfigureAwait(false);
                        return TextResult($"Cleared {cleared} transient style override(s).");
                    }

                    UiTarget target = BuildTargetFromArgs(a.Key, a.Text, a.AriaLabel, null, null, null);
                    if (a.Reset)
                    {
                        await driver.ClearStyleOverrideAsync(target, ct).ConfigureAwait(false);
                        return TextResult($"Reset style override on {target.Describe()}.");
                    }

                    string? rawClasses = !string.IsNullOrWhiteSpace(a.Classes) ? a.Classes : a.TailwindClasses;
                    StyleOverridePatch patch = a.Patch ?? new StyleOverridePatch { TailwindClasses = rawClasses };
                    if (a.Patch is not null && !string.IsNullOrWhiteSpace(rawClasses) && string.IsNullOrWhiteSpace(a.Patch.TailwindClasses))
                    {
                        patch = new StyleOverridePatch
                        {
                            TailwindClasses = rawClasses,
                            PaddingAll = a.Patch.PaddingAll,
                            PaddingX = a.Patch.PaddingX,
                            PaddingY = a.Patch.PaddingY,
                            PaddingTop = a.Patch.PaddingTop,
                            PaddingRight = a.Patch.PaddingRight,
                            PaddingBottom = a.Patch.PaddingBottom,
                            PaddingLeft = a.Patch.PaddingLeft,
                            MarginAll = a.Patch.MarginAll,
                            MarginX = a.Patch.MarginX,
                            MarginY = a.Patch.MarginY,
                            MarginTop = a.Patch.MarginTop,
                            MarginRight = a.Patch.MarginRight,
                            MarginBottom = a.Patch.MarginBottom,
                            MarginLeft = a.Patch.MarginLeft,
                            Gap = a.Patch.Gap,
                            Width = a.Patch.Width,
                            Height = a.Patch.Height,
                            BorderRadius = a.Patch.BorderRadius,
                            BorderWidth = a.Patch.BorderWidth,
                            FontSize = a.Patch.FontSize,
                            FontWeight = a.Patch.FontWeight,
                            Opacity = a.Patch.Opacity,
                            Background = a.Patch.Background,
                            TextColor = a.Patch.TextColor,
                            BorderColor = a.Patch.BorderColor,
                            DisplayNone = a.Patch.DisplayNone,
                        };
                    }

                    await driver.SetStyleOverrideAsync(target, patch, ct).ConfigureAwait(false);
                    return TextResult($"Applied live style override to {target.Describe()}.");
                }

            case "interact":
                {
                    if (args is not { ValueKind: JsonValueKind.Object } el)
                    {
                        return ErrorToolResult("Missing arguments object for 'interact'.");
                    }

                    McpInteractArgs? a = JsonSerializer.Deserialize(el, RaviaDiagnosticsJsonContext.Default.McpInteractArgs);
                    if (a is null || string.IsNullOrWhiteSpace(a.Action))
                    {
                        return ErrorToolResult("Missing 'action' for 'interact'.");
                    }

                    return await ExecuteInteractToolAsync(driver, a, ct).ConfigureAwait(false);
                }

            case "get_runtime_errors":
                {
                    IReadOnlyList<RuntimeErrorRecord> errors = await driver.GetRuntimeErrorsAsync(ct).ConfigureAwait(false);
                    RuntimeErrorRecord[] arr = errors is RuntimeErrorRecord[] cast ? cast : [.. errors];
                    string json = JsonSerializer.Serialize(arr, RaviaDiagnosticsJsonContext.Default.RuntimeErrorRecordArray);
                    return TextResult(json);
                }

            case "get_plugins":
                {
                    DiagnosticsPluginsSnapshot plugins = await driver.GetPluginsAsync(ct).ConfigureAwait(false);
                    string json = JsonSerializer.Serialize(plugins, RaviaDiagnosticsJsonContext.Default.DiagnosticsPluginsSnapshot);
                    return TextResult(json);
                }

            default:
                return ErrorToolResult($"Unknown tool '{toolName}'.");
        }
    }

    private static async Task<McpCallToolResult> ExecuteInteractToolAsync(
        RaviaRemoteDriver driver,
        McpInteractArgs a,
        CancellationToken ct)
    {
        switch (a.Action.Trim())
        {
            case "tap":
                {
                    UiTarget t = BuildTargetFromArgs(a.Key, a.Text, a.AriaLabel, null, a.X, a.Y);
                    await driver.TapAsync(t, ct).ConfigureAwait(false);
                    return TextResult($"Tapped {t.Describe()}.");
                }

            case "doubleTap":
                {
                    UiTarget t = BuildTargetFromArgs(a.Key, a.Text, a.AriaLabel, null, a.X, a.Y);
                    await driver.DoubleTapAsync(t, ct).ConfigureAwait(false);
                    return TextResult($"Double-tapped {t.Describe()}.");
                }

            case "longPress":
                {
                    UiTarget t = BuildTargetFromArgs(a.Key, a.Text, a.AriaLabel, null, a.X, a.Y);
                    await driver.LongPressAsync(t, ct: ct).ConfigureAwait(false);
                    return TextResult($"Long-pressed {t.Describe()}.");
                }

            case "contextMenu":
                {
                    UiTarget t = BuildTargetFromArgs(a.Key, a.Text, a.AriaLabel, null, a.X, a.Y);
                    await driver.ContextMenuAsync(t, ct).ConfigureAwait(false);
                    return TextResult($"Opened context menu on {t.Describe()}.");
                }

            case "drag":
                {
                    if (!a.X.HasValue || !a.Y.HasValue || !a.ToX.HasValue || !a.ToY.HasValue)
                    {
                        return ErrorToolResult("'drag' requires x, y, toX, and toY coordinates.");
                    }

                    await driver.DragAsync(new UiPoint(a.X.Value, a.Y.Value), new UiPoint(a.ToX.Value, a.ToY.Value), ct: ct).ConfigureAwait(false);
                    return TextResult($"Dragged from ({a.X.Value:F1}, {a.Y.Value:F1}) to ({a.ToX.Value:F1}, {a.ToY.Value:F1}).");
                }

            case "enterText":
                {
                    UiTarget t = BuildTargetFromArgs(a.Key, a.Text, a.AriaLabel, null, a.X, a.Y);
                    await driver.EnterTextAsync(t, a.Value ?? string.Empty, a.ClearExisting, ct).ConfigureAwait(false);
                    return TextResult($"Entered text into {t.Describe()}.");
                }

            case "sendKey":
                {
                    KeyCode resolvedKey;
                    if (a.KeyCode.HasValue)
                    {
                        resolvedKey = a.KeyCode.Value;
                    }
                    else if (!string.IsNullOrWhiteSpace(a.Value) &&
                             Enum.TryParse(a.Value.Trim(), ignoreCase: true, out KeyCode parsedKey))
                    {
                        resolvedKey = parsedKey;
                    }
                    else
                    {
                        return ErrorToolResult("'sendKey' requires 'keyCode' or a valid KeyCode name in 'value'.");
                    }

                    await driver.SendKeyAsync(resolvedKey, a.Modifiers, ct).ConfigureAwait(false);
                    return TextResult($"Sent key {resolvedKey} ({a.Modifiers}).");
                }

            case "back":
                {
                    bool handled = await driver.BackAsync(ct).ConfigureAwait(false);
                    return TextResult($"Back navigation dispatched (handled={handled}).");
                }

            case "setTheme":
                {
                    RaviaThemeMode mode = a.Theme ?? RaviaThemeMode.Dark;
                    await driver.SetThemeAsync(mode, ct).ConfigureAwait(false);
                    return TextResult($"Switched theme to {mode}.");
                }

            case "waitSettled":
                {
                    SettleResult res = await driver.WaitForSettledAsync(ct: ct).ConfigureAwait(false);
                    return TextResult($"Settled={res.Settled} after {res.FramesAdvanced} step(s).");
                }

            default:
                return ErrorToolResult($"Unsupported interact action '{a.Action}'.");
        }
    }

    internal static string GenerateCSharpE2eTest(McpExportE2eArgs args, Uri endpoint)
    {
        string ns = SanitizeCSharpNamespace(args.Namespace, "App.Tests");
        string cls = SanitizeCSharpIdentifier(args.TestClassName, "GeneratedRaviaE2ETests");
        string method = SanitizeCSharpIdentifier(args.TestMethodName, "UserFlow_Succeeds");

        var sb = new StringBuilder(1024);
        sb.AppendLine("using Ravia;");
        sb.AppendLine("using Ravia.Diagnostics;");
        sb.AppendLine("using Ravia.Testing;");
        sb.AppendLine("using Xunit;");
        sb.AppendLine();
        sb.Append("namespace ").Append(ns).AppendLine(";");
        sb.AppendLine();
        sb.Append("public sealed class ").AppendLine(cls);
        sb.AppendLine("{");
        sb.AppendLine("    [Fact]");
        sb.Append("    public async Task ").Append(method).AppendLine("_LiveRemote()");
        sb.AppendLine("    {");
        sb.Append("        await using IRaviaDriver driver = await RaviaRemoteDriver.ConnectAsync(new Uri(")
            .Append(FormatCSharpStringLiteral(endpoint.ToString()))
            .AppendLine("));");
        sb.AppendLine("        await RunFlowAsync(driver);");
        sb.AppendLine("    }");
        if (!string.IsNullOrWhiteSpace(args.RootComponentType))
        {
            string rootType = SanitizeCSharpIdentifier(args.RootComponentType, "MainView");
            sb.AppendLine();
            sb.AppendLine("    [Fact]");
            sb.Append("    public async Task ").Append(method).AppendLine("_Headless()");
            sb.AppendLine("    {");
            sb.Append("        using var host = RaviaTestHost.Create(new ").Append(rootType).AppendLine("());");
            sb.AppendLine("        await RunFlowAsync(host);");
            sb.AppendLine("    }");
        }

        sb.AppendLine();
        sb.AppendLine("    private static async Task RunFlowAsync(IRaviaDriver driver)");
        sb.AppendLine("    {");
        sb.AppendLine("        await driver.WaitForSettledAsync();");

        ExportedE2eStep[] steps = args.Steps ?? [];
        for (int i = 0; i < steps.Length; i++)
        {
            ExportedE2eStep s = steps[i];
            string targetExpr = FormatTargetExpression(s);
            switch (s.Action)
            {
                case "tap":
                    sb.Append("        await driver.TapAsync(").Append(targetExpr).AppendLine(");");
                    break;
                case "doubleTap":
                    sb.Append("        await driver.DoubleTapAsync(").Append(targetExpr).AppendLine(");");
                    break;
                case "longPress":
                    sb.Append("        await driver.LongPressAsync(").Append(targetExpr).AppendLine(");");
                    break;
                case "contextMenu":
                    sb.Append("        await driver.ContextMenuAsync(").Append(targetExpr).AppendLine(");");
                    break;
                case "enterText":
                    sb.Append("        await driver.EnterTextAsync(")
                        .Append(targetExpr).Append(", ")
                        .Append(FormatCSharpStringLiteral(s.Value ?? string.Empty))
                        .Append(", clearExisting: ")
                        .Append(s.ClearExisting ? "true" : "false")
                        .AppendLine(");");
                    break;
                case "sendKey":
                    {
                        string keyIdent = Enum.TryParse<KeyCode>(s.Value, ignoreCase: true, out KeyCode parsedKey)
                            ? parsedKey.ToString()
                            : "Enter";
                        sb.Append("        await driver.SendKeyAsync(KeyCode.").Append(keyIdent).AppendLine(");");
                        break;
                    }
                case "back":
                    sb.AppendLine("        _ = await driver.BackAsync();");
                    break;
                case "waitSettled":
                    sb.AppendLine("        await driver.WaitForSettledAsync();");
                    break;
                case "assertVisible":
                    if (!string.IsNullOrEmpty(s.Key))
                    {
                        sb.Append("        Assert.NotNull(await driver.FindByKeyAsync(")
                            .Append(FormatCSharpStringLiteral(s.Key)).AppendLine("));");
                    }
                    else if (!string.IsNullOrEmpty(s.Text))
                    {
                        sb.Append("        Assert.NotNull(await driver.FindByTextAsync(")
                            .Append(FormatCSharpStringLiteral(s.Text)).AppendLine("));");
                    }

                    break;
                case "assertText":
                    sb.Append("        Assert.NotNull(await driver.FindByTextAsync(")
                        .Append(FormatCSharpStringLiteral(s.Value ?? s.Text ?? string.Empty))
                        .AppendLine("));");
                    break;
            }
        }

        sb.AppendLine("        Assert.Empty(await driver.GetRuntimeErrorsAsync());");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    internal static string FormatCSharpStringLiteral(string value)
    {
        var sb = new StringBuilder(value.Length + 8);
        sb.Append('"');
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                case '\0': sb.Append("\\0"); break;
                default:
                    if (char.IsControl(c) || c is '\u2028' or '\u2029')
                    {
                        sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        sb.Append('"');
        return sb.ToString();
    }

    private static string FormatTargetExpression(ExportedE2eStep step)
    {
        if (!string.IsNullOrEmpty(step.Key))
        {
            return $"UiTarget.ByKey({FormatCSharpStringLiteral(step.Key)})";
        }

        if (!string.IsNullOrEmpty(step.AriaLabel))
        {
            return $"UiTarget.ByAriaLabel({FormatCSharpStringLiteral(step.AriaLabel)})";
        }

        return $"UiTarget.ByText({FormatCSharpStringLiteral(step.Text ?? string.Empty)})";
    }

    private static UiTarget BuildTargetFromArgs(
        string? key,
        string? text,
        string? ariaLabel,
        uint? nodeIndex,
        float? x,
        float? y)
    {
        if (!string.IsNullOrEmpty(key))
        {
            return UiTarget.ByKey(key);
        }

        if (!string.IsNullOrEmpty(ariaLabel))
        {
            return UiTarget.ByAriaLabel(ariaLabel);
        }

        if (!string.IsNullOrEmpty(text))
        {
            return UiTarget.ByText(text);
        }

        if (nodeIndex.HasValue)
        {
            return new UiTarget(UiTargetKind.Element, NodeIndex: nodeIndex.Value);
        }

        if (x.HasValue && y.HasValue)
        {
            return UiTarget.At(x.Value, y.Value);
        }

        throw new ArgumentException("Specify one of 'key', 'text', 'ariaLabel', 'nodeIndex', or ('x', 'y') to identify a UI target.");
    }

    private static async Task<(byte[]? Bytes, bool UsedContentLength)> ReadNextMessageAsync(Stream input, CancellationToken ct)
    {
        using var lineBuf = new MemoryStream(256);
        byte[] oneByte = new byte[1];
        while (true)
        {
            lineBuf.SetLength(0);
            bool eof = false;
            while (true)
            {
                int r = await input.ReadAsync(oneByte.AsMemory(0, 1), ct).ConfigureAwait(false);
                if (r == 0)
                {
                    eof = true;
                    break;
                }

                byte b = oneByte[0];
                if (b == (byte)'\n')
                {
                    break;
                }

                if (b != (byte)'\r')
                {
                    if (lineBuf.Length >= MaxMcpMessageBytes)
                    {
                        throw new InvalidOperationException("MCP stdio line exceeded 4 MiB limit.");
                    }

                    lineBuf.WriteByte(b);
                }
            }

            if (lineBuf.Length == 0)
            {
                if (eof)
                {
                    return (null, false);
                }

                continue;
            }

            ReadOnlySpan<byte> firstLine = lineBuf.GetBuffer().AsSpan(0, (int)lineBuf.Length);
            if (StartsWithContentLength(firstLine, out int contentLength))
            {
                // Drain remaining HTTP-style headers until blank line.
                while (true)
                {
                    lineBuf.SetLength(0);
                    while (true)
                    {
                        int r = await input.ReadAsync(oneByte.AsMemory(0, 1), ct).ConfigureAwait(false);
                        if (r == 0 || oneByte[0] == (byte)'\n')
                        {
                            break;
                        }

                        if (oneByte[0] != (byte)'\r')
                        {
                            lineBuf.WriteByte(oneByte[0]);
                        }
                    }

                    if (lineBuf.Length == 0)
                    {
                        break;
                    }
                }

                if (contentLength < 0 || contentLength > MaxMcpMessageBytes)
                {
                    throw new InvalidOperationException($"Invalid MCP Content-Length: {contentLength}.");
                }

                byte[] body = new byte[contentLength];
                int offset = 0;
                while (offset < contentLength)
                {
                    int n = await input.ReadAsync(body.AsMemory(offset, contentLength - offset), ct).ConfigureAwait(false);
                    if (n == 0)
                    {
                        return (null, true);
                    }

                    offset += n;
                }

                return (body, true);
            }

            return (firstLine.ToArray(), false);
        }
    }

    private static bool StartsWithContentLength(ReadOnlySpan<byte> line, out int length)
    {
        length = 0;
        ReadOnlySpan<byte> prefix = "Content-Length:"u8;
        if (line.Length <= prefix.Length)
        {
            return false;
        }

        string headerPrefix = Encoding.ASCII.GetString(line[..prefix.Length]);
        if (!headerPrefix.Equals("Content-Length:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string numText = Encoding.ASCII.GetString(line[prefix.Length..]).Trim();
        return int.TryParse(numText, NumberStyles.Integer, CultureInfo.InvariantCulture, out length);
    }

    private static async Task WriteMessageAsync(Stream output, byte[] utf8Json, bool useContentLength, CancellationToken ct)
    {
        if (useContentLength)
        {
            byte[] header = Utf8NoBom.GetBytes($"Content-Length: {utf8Json.Length.ToString(CultureInfo.InvariantCulture)}\r\n\r\n");
            await output.WriteAsync(header, ct).ConfigureAwait(false);
            await output.WriteAsync(utf8Json, ct).ConfigureAwait(false);
        }
        else
        {
            await output.WriteAsync(utf8Json, ct).ConfigureAwait(false);
            byte[] nl = "\n"u8.ToArray();
            await output.WriteAsync(nl, ct).ConfigureAwait(false);
        }

        await output.FlushAsync(ct).ConfigureAwait(false);
    }

    private static byte[] SerializeSuccess<T>(
        JsonElement? id,
        T result,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
    {
        var resp = new JsonRpcResponseEnvelope
        {
            Id = id,
            Result = JsonSerializer.SerializeToElement(result, typeInfo),
        };
        return JsonSerializer.SerializeToUtf8Bytes(resp, RaviaDiagnosticsJsonContext.Default.JsonRpcResponseEnvelope);
    }

    private static byte[] SerializeError(JsonElement? id, int code, string message)
    {
        var resp = new JsonRpcResponseEnvelope
        {
            Id = id,
            Error = new JsonRpcErrorDetail(code, message),
        };
        return JsonSerializer.SerializeToUtf8Bytes(resp, RaviaDiagnosticsJsonContext.Default.JsonRpcResponseEnvelope);
    }

    private static McpCallToolResult TextResult(string text) =>
        new([new McpContentBlock("text", Text: text)], IsError: false);

    private static McpCallToolResult ErrorToolResult(string error) =>
        new([new McpContentBlock("text", Text: error)], IsError: true);

    private static string SanitizeCSharpIdentifier(string? candidate, string fallback)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return fallback;
        }

        var sb = new StringBuilder(candidate.Length);
        for (int i = 0; i < candidate.Length; i++)
        {
            char c = candidate[i];
            if ((sb.Length == 0 && (char.IsLetter(c) || c == '_')) ||
                (sb.Length > 0 && (char.IsLetterOrDigit(c) || c == '_')))
            {
                sb.Append(c);
            }
        }

        return sb.Length > 0 ? sb.ToString() : fallback;
    }

    private static string SanitizeCSharpNamespace(string? candidate, string fallback)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return fallback;
        }

        string[] parts = candidate.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return fallback;
        }

        var sanitized = new string[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            sanitized[i] = SanitizeCSharpIdentifier(parts[i], "Tests");
        }

        return string.Join('.', sanitized);
    }

    private static McpToolDefinition[] BuildToolDefinitions() =>
    [
        new(
            "screenshot",
            "Captures a live Rgba8Unorm PNG screenshot of the running Ravia UI window, iOS Simulator, or Android Emulator.",
            ParseSchema("""{"type":"object","properties":{}}""")),
        new(
            "inspect_tree",
            "Returns the live Ravia UI Layout Geometry JSON visual tree snapshot (bounds, clip, colors, roles, TestIds).",
            ParseSchema("""{"type":"object","properties":{}}""")),
        new(
            "inspect_element",
            "Resolves compile-time .ravia file/line/column SourceMap, raw Class tokens, box-model edges, and reflection-free component state.",
            ParseSchema("""{"type":"object","properties":{"key":{"type":"string"},"text":{"type":"string"},"ariaLabel":{"type":"string"},"nodeIndex":{"type":"integer"},"x":{"type":"number"},"y":{"type":"number"}}}""")),
        new(
            "tweak_style",
            "Applies or resets transient Tailwind utility classes or StyleOverride patches on a live element without recompiling.",
            ParseSchema("""{"type":"object","properties":{"key":{"type":"string"},"text":{"type":"string"},"ariaLabel":{"type":"string"},"classes":{"type":"string"},"tailwindClasses":{"type":"string"},"patch":{"type":"object"},"reset":{"type":"boolean"},"resetAll":{"type":"boolean"}}}""")),
        new(
            "interact",
            "Executes a live UI interaction (tap, doubleTap, longPress, contextMenu, drag, enterText, sendKey, back, setTheme, waitSettled).",
            ParseSchema("""{"type":"object","required":["action"],"properties":{"action":{"type":"string"},"key":{"type":"string"},"text":{"type":"string"},"ariaLabel":{"type":"string"},"value":{"type":"string"},"keyCode":{"type":"string"},"modifiers":{"type":"string"},"theme":{"type":"string"},"clearExisting":{"type":"boolean"},"x":{"type":"number"},"y":{"type":"number"},"toX":{"type":"number"},"toY":{"type":"number"}}}""")),
        new(
            "get_runtime_errors",
            "Returns unhandled synchronous and asynchronous component/UI exceptions captured since app startup.",
            ParseSchema("""{"type":"object","properties":{}}""")),
        new(
            "get_plugins",
            "Returns the startup snapshot of CNG-generated and manual IRaviaPlugin registrations, including claimed bridge services and NativeView keys.",
            ParseSchema("""{"type":"object","properties":{}}""")),
        new(
            "export_e2e_test",
            "Generates a complete, C#-escaped IRaviaDriver xUnit E2E test from recorded interaction steps.",
            ParseSchema("""{"type":"object","properties":{"namespace":{"type":"string"},"testClassName":{"type":"string"},"testMethodName":{"type":"string"},"rootComponentType":{"type":"string"},"steps":{"type":"array","items":{"type":"object","required":["action"],"properties":{"action":{"type":"string"},"key":{"type":"string"},"text":{"type":"string"},"ariaLabel":{"type":"string"},"value":{"type":"string"},"clearExisting":{"type":"boolean"}}}}}}""")),
    ];

    private static JsonElement ParseSchema(string rawJson)
    {
        using JsonDocument doc = JsonDocument.Parse(rawJson);
        return doc.RootElement.Clone();
    }
}
