using System.Globalization;
using System.Text;
using System.Text.Json;
using Ravia.Diagnostics;
using Ravia.Diagnostics.Mcp;
using Ravia.Tests;
using Ravia.Tools.Tests.Components;
using Xunit;

namespace Ravia.Tools.Tests;

[Collection("M4d1DiagnosticsNonParallel")]
public sealed class M4d1McpAndMobileHelpersTests
{
    [Fact]
    public async Task McpStdioServer_EmitsNoUtf8BomHandlesNotificationsAndExportsEscapedE2eTest()
    {
        await using DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase> rig =
            await DiagnosticsLoopbackRig<M4d1DiagnosticsShowcase>.StartAsync(
                static () => new M4d1DiagnosticsShowcase());

        var mcpOptions = new RaviaMcpServerOptions
        {
            DiagnosticsEndpoint = rig.Endpoint,
        };

        // 1. Line-delimited JSON-RPC mode:
        //    - initialize (id: 1)
        //    - notifications/initialized (NO id -> MUST produce 0 response lines!)
        //    - ping (id: 2)
        //    - tools/list (id: 3)
        //    - tools/call screenshot, inspect_tree, inspect_element, tweak_style, interact, get_runtime_errors, export_e2e_test (ids 4..10)
        string trickyText = "Line1\nLine2\r\t\"Quoted\" \\Slash\\ \0Null";
        string[] requests =
        [
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05"}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            """{"jsonrpc":"2.0","id":2,"method":"ping"}""",
            """{"jsonrpc":"2.0","id":3,"method":"tools/list"}""",
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"screenshot","arguments":{}}}""",
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"inspect_tree","arguments":{}}}""",
            """{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"inspect_element","arguments":{"key":"save-btn"}}}""",
            """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"tweak_style","arguments":{"key":"save-btn","tailwindClasses":"px-6 py-3 bg-accent rounded-xl"}}}""",
            """{"jsonrpc":"2.0","id":8,"method":"tools/call","params":{"name":"interact","arguments":{"action":"tap","key":"save-btn"}}}""",
            """{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":"get_runtime_errors","arguments":{}}}""",
            BuildExportE2eRequestJson(id: 10, trickyText),
        ];

        byte[] inputBytes = new UTF8Encoding(false).GetBytes(string.Join("\n", requests) + "\n");
        using var inputStream = new MemoryStream(inputBytes);
        using var outputStream = new MemoryStream();

        int exitCode = await RaviaDiagnosticsMcpServer.RunAsync(inputStream, outputStream, mcpOptions);
        Assert.Equal(0, exitCode);

        byte[] rawOutput = outputStream.ToArray();
        Assert.NotEmpty(rawOutput);

        // Verify ZERO UTF-8 BOM (0xEF, 0xBB, 0xBF) at stream start or anywhere inside!
        Assert.False(
            rawOutput.Length >= 3 && rawOutput[0] == 0xEF && rawOutput[1] == 0xBB && rawOutput[2] == 0xBF,
            "MCP stdio output stream must never emit a UTF-8 BOM.");

        string outputText = Encoding.UTF8.GetString(rawOutput);
        string[] lines = outputText.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        // 11 messages sent, 1 was notifications/initialized -> MUST emit exactly 10 single-line JSON-RPC responses!
        Assert.Equal(10, lines.Length);

        foreach (string line in lines)
        {
            Assert.DoesNotContain("\r", line, StringComparison.Ordinal);
            using JsonDocument doc = JsonDocument.Parse(line);
            Assert.Equal("2.0", doc.RootElement.GetProperty("jsonrpc").GetString());
        }

        // Verify tools/list (response index 2 -> id 3) exposes all 8 tools (including M9c.3 get_plugins) AND complete inputSchema properties.
        using (JsonDocument toolsDoc = JsonDocument.Parse(lines[2]))
        {
            JsonElement toolsArr = toolsDoc.RootElement.GetProperty("result").GetProperty("tools");
            Assert.Equal(8, toolsArr.GetArrayLength());
            string rawToolsJson = toolsArr.GetRawText();
            Assert.Contains("\"get_plugins\"", rawToolsJson, StringComparison.Ordinal);
            Assert.Contains("\"keyCode\"", rawToolsJson, StringComparison.Ordinal);
            Assert.Contains("\"modifiers\"", rawToolsJson, StringComparison.Ordinal);
            Assert.Contains("\"theme\"", rawToolsJson, StringComparison.Ordinal);
            Assert.Contains("\"tailwindClasses\"", rawToolsJson, StringComparison.Ordinal);
            Assert.Contains("\"patch\"", rawToolsJson, StringComparison.Ordinal);
            Assert.Contains("\"rootComponentType\"", rawToolsJson, StringComparison.Ordinal);
        }

        // Verify valid tool calls in batch 1 (indices 3..9 -> ids 4..10) all succeeded without isError!
        for (int idx = 3; idx <= 9; idx++)
        {
            using JsonDocument okDoc = JsonDocument.Parse(lines[idx]);
            JsonElement res = okDoc.RootElement.GetProperty("result");
            Assert.False(res.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean(), $"Unexpected MCP tool error at index {idx}: {lines[idx]}");
        }

        // Verify screenshot (response index 3 -> id 4) returned an image/png content block.
        using (JsonDocument shotDoc = JsonDocument.Parse(lines[3]))
        {
            JsonElement content = shotDoc.RootElement.GetProperty("result").GetProperty("content");
            Assert.Contains(content.EnumerateArray(), c => c.GetProperty("type").GetString() == "image" && c.GetProperty("mimeType").GetString() == "image/png");
        }

        // Verify interact tap incremented SaveCount on the live app!
        Assert.Equal(1, await rig.InvokeOnUiAsync(static h => h.Root.SaveCount));

        // Verify export_e2e_test (response index 9 -> id 10) properly C#-escaped newlines, quotes, backslashes, tabs, and \0!
        using (JsonDocument exportDoc = JsonDocument.Parse(lines[9]))
        {
            string generatedCsharp = exportDoc.RootElement
                .GetProperty("result")
                .GetProperty("content")[0]
                .GetProperty("text")
                .GetString()!;

            Assert.Contains("RaviaTestHost.Create", generatedCsharp, StringComparison.Ordinal);
            Assert.Contains("RaviaRemoteDriver.ConnectAsync", generatedCsharp, StringComparison.Ordinal);
            Assert.Contains("\\n", generatedCsharp, StringComparison.Ordinal);
            Assert.Contains("\\r", generatedCsharp, StringComparison.Ordinal);
            Assert.Contains("\\t", generatedCsharp, StringComparison.Ordinal);
            Assert.Contains("\\\"Quoted\\\"", generatedCsharp, StringComparison.Ordinal);
            Assert.Contains("\\\\Slash\\\\", generatedCsharp, StringComparison.Ordinal);
            Assert.Contains("\\0Null", generatedCsharp, StringComparison.Ordinal);
            Assert.DoesNotContain("\0", generatedCsharp, StringComparison.Ordinal);
        }

        // 2. Content-Length header framing mode + reset tweak_style + clear overrides!
        string framedPayload = """{"jsonrpc":"2.0","id":99,"method":"tools/call","params":{"name":"tweak_style","arguments":{"resetAll":true}}}""";
        byte[] framedBody = new UTF8Encoding(false).GetBytes(framedPayload);
        byte[] framedHeader = Encoding.ASCII.GetBytes($"Content-Length: {framedBody.Length.ToString(CultureInfo.InvariantCulture)}\r\n\r\n");

        using var framedIn = new MemoryStream();
        framedIn.Write(framedHeader);
        framedIn.Write(framedBody);
        framedIn.Position = 0;
        using var framedOut = new MemoryStream();

        Assert.Equal(0, await RaviaDiagnosticsMcpServer.RunAsync(framedIn, framedOut, mcpOptions));
        string framedReply = Encoding.UTF8.GetString(framedOut.ToArray());
        Assert.StartsWith("Content-Length: ", framedReply, StringComparison.Ordinal);
        int bodyStart = framedReply.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        Assert.True(bodyStart > 0);
        using JsonDocument framedJson = JsonDocument.Parse(framedReply[(bodyStart + 4)..]);
        Assert.Equal(99, framedJson.RootElement.GetProperty("id").GetInt32());
        Assert.False(await rig.InvokeOnUiAsync(static h => h.ComponentHost.HasDiagnosticsOverrides));

        // 3. Additional MCP interact actions (doubleTap, longPress, contextMenu, enterText, sendKey, drag, back, setTheme, waitSettled),
        //    single-target tweak_style reset, and JSON-RPC error handling!
        string[] extraRequests =
        [
            """{"jsonrpc":"2.0","id":11,"method":"tools/call","params":{"name":"interact","arguments":{"action":"doubleTap","ariaLabel":"Save Changes"}}}""",
            """{"jsonrpc":"2.0","id":12,"method":"tools/call","params":{"name":"interact","arguments":{"action":"longPress","key":"save-btn"}}}""",
            """{"jsonrpc":"2.0","id":13,"method":"tools/call","params":{"name":"interact","arguments":{"action":"contextMenu","key":"save-btn"}}}""",
            """{"jsonrpc":"2.0","id":14,"method":"tools/call","params":{"name":"interact","arguments":{"action":"enterText","key":"name-input","value":"Linus","clearExisting":true}}}""",
            """{"jsonrpc":"2.0","id":15,"method":"tools/call","params":{"name":"interact","arguments":{"action":"sendKey","value":"Enter"}}}""",
            """{"jsonrpc":"2.0","id":16,"method":"tools/call","params":{"name":"interact","arguments":{"action":"drag","x":100,"y":400,"toX":100,"toY":320}}}""",
            """{"jsonrpc":"2.0","id":17,"method":"tools/call","params":{"name":"interact","arguments":{"action":"back"}}}""",
            """{"jsonrpc":"2.0","id":18,"method":"tools/call","params":{"name":"interact","arguments":{"action":"setTheme","theme":"Light"}}}""",
            """{"jsonrpc":"2.0","id":19,"method":"tools/call","params":{"name":"interact","arguments":{"action":"waitSettled"}}}""",
            """{"jsonrpc":"2.0","id":20,"method":"tools/call","params":{"name":"tweak_style","arguments":{"key":"save-btn","classes":"px-4","patch":{"height":46}}}}""",
            """{"jsonrpc":"2.0","id":21,"method":"tools/call","params":{"name":"tweak_style","arguments":{"key":"save-btn","reset":true}}}""",
            """{"jsonrpc":"2.0","id":22,"method":"tools/call","params":{"name":"does_not_exist","arguments":{}}}""",
            """{"jsonrpc":"2.0","id":23,"method":"unknown.method"}""",
            """{broken json""",
        ];

        using var extraIn = new MemoryStream(new UTF8Encoding(false).GetBytes(string.Join("\n", extraRequests) + "\n"));
        using var extraOut = new MemoryStream();
        Assert.Equal(0, await RaviaDiagnosticsMcpServer.RunAsync(extraIn, extraOut, mcpOptions));
        string[] extraLines = Encoding.UTF8.GetString(extraOut.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(extraRequests.Length, extraLines.Length);
        // Indices 0..10 (ids 11..21, including sendKey with "value":"Enter"!) MUST succeed with isError == false!
        for (int idx = 0; idx <= 10; idx++)
        {
            using JsonDocument okExtra = JsonDocument.Parse(extraLines[idx]);
            JsonElement res = okExtra.RootElement.GetProperty("result");
            Assert.False(res.TryGetProperty("isError", out JsonElement isErr) && isErr.GetBoolean(), $"Unexpected MCP tool error at extra index {idx}: {extraLines[idx]}");
        }

        // Index 11 (id 22: unknown tool) returns isError == true.
        using (JsonDocument errToolDoc = JsonDocument.Parse(extraLines[11]))
        {
            Assert.True(errToolDoc.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
        }

        Assert.Contains("-32601", extraLines[^2], StringComparison.Ordinal);
        Assert.Contains("-32700", extraLines[^1], StringComparison.Ordinal);
        Assert.Equal("Linus", await rig.InvokeOnUiAsync(static h => h.Root.NameValue));
    }

    [Fact]
    public async Task MobileHelpers_BuildExactAdbAndSimCtlArgsAndRejectShellMetacharacters()
    {
        var runner = new RecordingCommandRunner();

        // 1. Android port forward + remove + runtime permission grants (with device serial).
        await MobileDiagnosticsHelper.ForwardAndroidPortAsync(
            hostPort: 5921,
            devicePort: 5921,
            deviceSerial: "emulator-5554",
            runner: runner);

        await MobileDiagnosticsHelper.GrantAndroidPermissionsAsync(
            packageName: "com.ravia.sample",
            permissions:
            [
                "android.permission.POST_NOTIFICATIONS",
                "android.permission.ACCESS_FINE_LOCATION",
            ],
            deviceSerial: "127.0.0.1:5555",
            runner: runner);

        await MobileDiagnosticsHelper.RemoveAndroidPortForwardAsync(
            hostPort: 5921,
            deviceSerial: "emulator-5554",
            runner: runner);

        // 2. iOS Simulator privacy pre-grant via xcrun simctl privacy.
        await MobileDiagnosticsHelper.GrantIosSimulatorPrivacyAsync(
            bundleId: "com.ravia.sample.ios",
            services: ["photos", "location-always"],
            simulatorUdid: "booted",
            runner: runner);

        Assert.Equal(6, runner.Calls.Count);
        AssertCall(runner.Calls[0], "adb", "-s", "emulator-5554", "forward", "tcp:5921", "tcp:5921");
        AssertCall(runner.Calls[1], "adb", "-s", "127.0.0.1:5555", "shell", "pm", "grant", "com.ravia.sample", "android.permission.POST_NOTIFICATIONS");
        AssertCall(runner.Calls[2], "adb", "-s", "127.0.0.1:5555", "shell", "pm", "grant", "com.ravia.sample", "android.permission.ACCESS_FINE_LOCATION");
        AssertCall(runner.Calls[3], "adb", "-s", "emulator-5554", "forward", "--remove", "tcp:5921");
        AssertCall(runner.Calls[4], "xcrun", "simctl", "privacy", "booted", "grant", "photos", "com.ravia.sample.ios");
        AssertCall(runner.Calls[5], "xcrun", "simctl", "privacy", "booted", "grant", "location-always", "com.ravia.sample.ios");

        // 3. Reject shell metacharacters, spaces, quotes, slashes, colons (where disallowed), and out-of-range ports!
        string[] unsafeInputs =
        [
            "com.ravia;rm -rf /",
            "com.ravia app",
            "com.ravia\"quote",
            "com.ravia'quote",
            "com/ravia/slash",
            "com.ravia$env",
            "-leading-dash",
        ];

        foreach (string bad in unsafeInputs)
        {
            await Assert.ThrowsAnyAsync<ArgumentException>(() =>
                MobileDiagnosticsHelper.GrantAndroidPermissionsAsync(bad, ["android.permission.CAMERA"], runner: runner));
            await Assert.ThrowsAnyAsync<ArgumentException>(() =>
                MobileDiagnosticsHelper.GrantAndroidPermissionsAsync("com.ravia.ok", [bad], runner: runner));
            await Assert.ThrowsAnyAsync<ArgumentException>(() =>
                MobileDiagnosticsHelper.GrantIosSimulatorPrivacyAsync(bad, ["photos"], runner: runner));
            await Assert.ThrowsAnyAsync<ArgumentException>(() =>
                MobileDiagnosticsHelper.GrantIosSimulatorPrivacyAsync("com.ravia.ok", [bad], runner: runner));
        }

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            MobileDiagnosticsHelper.ForwardAndroidPortAsync(hostPort: 0, runner: runner));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            MobileDiagnosticsHelper.ForwardAndroidPortAsync(hostPort: 70000, runner: runner));

        // 4. Non-zero subprocess exit code surfaces descriptive InvalidOperationException.
        runner.NextResult = new ProcessCommandResult(1, string.Empty, "error: device not found");
        InvalidOperationException procEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MobileDiagnosticsHelper.ForwardAndroidPortAsync(runner: runner));
        Assert.Contains("device not found", procEx.Message, StringComparison.Ordinal);
    }

    private static string BuildExportE2eRequestJson(int id, string textToType)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WriteNumber("id", id);
            writer.WriteString("method", "tools/call");
            writer.WriteStartObject("params");
            writer.WriteString("name", "export_e2e_test");
            writer.WriteStartObject("arguments");
            writer.WriteString("testMethodName", "GeneratedCheckoutFlow");
            writer.WriteString("rootComponentType", "M4d1DiagnosticsShowcase");
            writer.WriteStartArray("steps");

            writer.WriteStartObject();
            writer.WriteString("action", "enterText");
            writer.WriteString("key", "name-input");
            writer.WriteString("value", textToType);
            writer.WriteEndObject();

            writer.WriteStartObject();
            writer.WriteString("action", "tap");
            writer.WriteString("text", "Save \"Now\"");
            writer.WriteEndObject();

            writer.WriteStartObject();
            writer.WriteString("action", "assertVisible");
            writer.WriteString("key", "save-btn");
            writer.WriteEndObject();

            writer.WriteStartObject();
            writer.WriteString("action", "doubleTap");
            writer.WriteString("ariaLabel", "Save Changes");
            writer.WriteEndObject();

            writer.WriteStartObject();
            writer.WriteString("action", "longPress");
            writer.WriteString("key", "save-btn");
            writer.WriteEndObject();

            writer.WriteStartObject();
            writer.WriteString("action", "contextMenu");
            writer.WriteString("key", "save-btn");
            writer.WriteEndObject();

            writer.WriteStartObject();
            writer.WriteString("action", "sendKey");
            writer.WriteString("value", "Enter");
            writer.WriteEndObject();

            writer.WriteStartObject();
            writer.WriteString("action", "back");
            writer.WriteEndObject();

            writer.WriteStartObject();
            writer.WriteString("action", "waitSettled");
            writer.WriteEndObject();

            writer.WriteStartObject();
            writer.WriteString("action", "assertText");
            writer.WriteString("value", "Saved");
            writer.WriteEndObject();

            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void AssertCall((string FileName, string[] Args) actual, string expectedFile, params string[] expectedArgs)
    {
        Assert.Equal(expectedFile, actual.FileName);
        Assert.Equal(expectedArgs, actual.Args);
    }

    private sealed class RecordingCommandRunner : IProcessCommandRunner
    {
        public List<(string FileName, string[] Args)> Calls { get; } = new();

        public ProcessCommandResult NextResult { get; set; } = new(0, string.Empty, string.Empty);

        public Task<ProcessCommandResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            Calls.Add((fileName, arguments.ToArray()));
            return Task.FromResult(NextResult);
        }
    }
}
