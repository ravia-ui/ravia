using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ravia.Gpu;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Engine.Tests;

/// <summary>
/// Verifies the DX3 W5.1 managed software renderer permission matrix (<c>Ravia.EnableSoftwareRenderer</c>),
/// 0 B GC rejection, truthful <see cref="RaviaNativeRendererCapabilities.IsSoftwareCompiled"/> reporting,
/// and separate-process enforcement against byte-for-byte identical <c>libravia_native</c> binaries.
/// </summary>
[Collection("EngineHeadlessAndZeroGc")]
public sealed class SoftwareRendererPolicyTests(ITestOutputHelper output)
{
    private const string ChildModeEnv = "RAVIA_SW_POLICY_CHILD_MODE";
    private const string ChildResultPathEnv = "RAVIA_SW_POLICY_RESULT_PATH";

    [Theory]
    [InlineData(false, false, false, nameof(RaviaSoftwareRendererSwitchState.Unset), true, true)]
    [InlineData(false, true, false, nameof(RaviaSoftwareRendererSwitchState.Unset), true, true)]
    [InlineData(true, true, false, nameof(RaviaSoftwareRendererSwitchState.Enabled), true, true)]
    [InlineData(true, false, false, nameof(RaviaSoftwareRendererSwitchState.Disabled), false, false)]
    [InlineData(false, false, true, nameof(RaviaSoftwareRendererSwitchState.Unset), false, false)]
    [InlineData(false, true, true, nameof(RaviaSoftwareRendererSwitchState.Unset), false, false)]
    [InlineData(true, true, true, nameof(RaviaSoftwareRendererSwitchState.Enabled), true, false)]
    [InlineData(true, false, true, nameof(RaviaSoftwareRendererSwitchState.Disabled), false, false)]
    public void PolicyMatrix_AllDesktopAndMobileCells_MatchW51Contract(
        bool hasSwitch,
        bool switchValue,
        bool isMobile,
        string expectedSwitchState,
        bool expectedDirectAllowed,
        bool expectedHostFallbackAllowed)
    {
        RaviaSoftwareRendererPolicyState state = RaviaSoftwareRendererPolicy.Evaluate(hasSwitch, switchValue, isMobile);

        Assert.Equal(hasSwitch, state.HasExplicitSwitch);
        Assert.Equal(hasSwitch && switchValue, state.ExplicitSwitchValue);
        Assert.Equal(isMobile, state.IsMobile);
        Assert.Equal(expectedSwitchState, state.SwitchState.ToString());
        Assert.Equal(expectedDirectAllowed, state.IsDirectCreationAllowed);
        Assert.Equal(expectedHostFallbackAllowed, state.IsHostAutomaticFallbackAllowed);

        if (isMobile)
        {
            Assert.False(state.IsHostAutomaticFallbackAllowed);
        }

        string label = RaviaSoftwareRendererPolicy.FormatPolicyLabel(state);
        Assert.False(string.IsNullOrWhiteSpace(label));
        if (!expectedDirectAllowed || !expectedHostFallbackAllowed)
        {
            string summary = RaviaSoftwareRendererPolicy.FormatDisabledSummary(state, forHostAutomaticFallback: !expectedHostFallbackAllowed && expectedDirectAllowed);
            string detail = RaviaSoftwareRendererPolicy.FormatDisabledDetail(state, forHostAutomaticFallback: !expectedHostFallbackAllowed && expectedDirectAllowed);
            Assert.False(string.IsNullOrWhiteSpace(summary));
            Assert.False(string.IsNullOrWhiteSpace(detail));
        }
    }

    [Fact]
    public void PolicyEvaluation_IsZeroGc_AndCurrentDesktopDefaultAllowsCreation()
    {
        // Warmup static initializer.
        RaviaSoftwareRendererPolicyState current = RaviaSoftwareRendererPolicy.Current;
        Assert.False(current.IsMobile);
        Assert.True(RaviaSoftwareRendererPolicy.IsAllowed);
        Assert.True(RaviaSoftwareRendererPolicy.IsHostFallbackAllowed);
        Assert.True(RaviaSoftwareRenderer.QueryNativeCapabilities().IsSoftwareCompiled);

        long before = GC.GetAllocatedBytesForCurrentThread();
        bool allowedAcc = true;
        for (int i = 0; i < 200; i++)
        {
            RaviaSoftwareRendererPolicyState deskOff = RaviaSoftwareRendererPolicy.Evaluate(true, false, isMobile: false);
            RaviaSoftwareRendererPolicyState mobOn = RaviaSoftwareRendererPolicy.Evaluate(true, true, isMobile: true);
            allowedAcc &= RaviaSoftwareRendererPolicy.IsAllowed && !deskOff.IsDirectCreationAllowed && mobOn.IsDirectCreationAllowed && !mobOn.IsHostAutomaticFallbackAllowed;
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allowedAcc);
        Assert.Equal(0L, delta);
    }

    [Fact]
    public void SoftwareRendererPolicy_ChildProcessProbe()
    {
        string? mode = Environment.GetEnvironmentVariable(ChildModeEnv);
        if (string.IsNullOrWhiteSpace(mode))
        {
            // Normal in-process test execution: verify default desktop behavior cleanly.
            Assert.True(RaviaSoftwareRenderer.QueryNativeCapabilities().IsSoftwareCompiled);
            Assert.True(RaviaSoftwareRendererPolicy.IsAllowed);
            return;
        }

        string resultPath = Environment.GetEnvironmentVariable(ChildResultPathEnv)
            ?? throw new InvalidOperationException($"{ChildResultPathEnv} must be set when {ChildModeEnv} is active.");

        RaviaNativeRendererCapabilities caps = RaviaSoftwareRenderer.QueryNativeCapabilities();
        string loadedPath = EngineProbeLibraryLoader.ResolveLoadedLibraryCanonicalPath();
        string loadedSha256 = EngineProbeLibraryLoader.ComputeSha256Hex(loadedPath);

        bool rawHasSwitch = AppContext.TryGetSwitch(RaviaSoftwareRendererPolicy.AppContextSwitchName, out bool rawSwitchValue);
        RaviaSoftwareRendererPolicyState desktopState = RaviaSoftwareRendererPolicy.Current;
        RaviaSoftwareRendererPolicyState mobileState = RaviaSoftwareRendererPolicy.Evaluate(rawHasSwitch, rawSwitchValue, isMobile: true);

        var opts = new RaviaSoftwareRendererOptions
        {
            Width = 64u,
            Height = 48u,
            PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
            Flags = 0u,
            MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
        };

        RaviaStatus tryCreateStatus = RaviaSoftwareRenderer.TryCreate(in opts, out RaviaSoftwareRenderer? created);
        bool createdNonNull = created is not null;
        created?.Dispose();

        long rejectedTryCreateGcBytes = -1;
        bool ctorThrewUnsupported = false;
        RaviaStatus ctorStatus = RaviaStatus.Ok;
        RaviaRendererFailureStage offscreenSwFailureStage = RaviaRendererFailureStage.None;
        string offscreenSwDetail = string.Empty;
        RaviaRendererBackendKind offscreenAutoBackend = RaviaRendererBackendKind.Unknown;

        if (string.Equals(mode, "false", StringComparison.Ordinal))
        {
            // Warm up rejection path once, then prove 0 B GC on TryCreate rejection.
            _ = RaviaSoftwareRenderer.TryCreate(in opts, out RaviaSoftwareRenderer? warmupRejected);
            warmupRejected?.Dispose();
            long beforeGc = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 64; i++)
            {
                RaviaStatus s = RaviaSoftwareRenderer.TryCreate(in opts, out RaviaSoftwareRenderer? r);
                if (s != RaviaStatus.Unsupported || r is not null)
                {
                    throw new InvalidOperationException($"Expected Unsupported + null renderer, got {s}.");
                }
            }

            rejectedTryCreateGcBytes = GC.GetAllocatedBytesForCurrentThread() - beforeGc;

            try
            {
                using var disallowed = new RaviaSoftwareRenderer(in opts);
            }
            catch (RaviaNativeException ex)
            {
                ctorThrewUnsupported = ex.Status == RaviaStatus.Unsupported;
                ctorStatus = ex.Status;
            }

            try
            {
                using RaviaOffscreenRenderer offscreenSw = RaviaOffscreenRenderer.CreateStandalone(
                    new OffscreenRenderOptions(64u, 48u, rendererMode: RaviaRendererMode.SoftwareOnly));
            }
            catch (RaviaRendererSelectionException ex)
            {
                offscreenSwFailureStage = ex.Failure.FailureStage;
                offscreenSwDetail = ex.Failure.Detail ?? string.Empty;
            }

            // Desktop GPU startup under Auto must still succeed when software rendering is disabled.
            using RaviaOffscreenRenderer offscreenAuto = RaviaOffscreenRenderer.CreateStandalone(
                new OffscreenRenderOptions(64u, 48u, rendererMode: RaviaRendererMode.Auto));
            offscreenAutoBackend = offscreenAuto.RendererInfo.ActiveBackend;
            Assert.True(offscreenAuto.RendererInfo.SoftwareCompiled);
        }
        else
        {
            using var allowed = new RaviaSoftwareRenderer(in opts);
            Assert.True(allowed.RendererInfo.SoftwareCompiled);
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, allowed.RendererInfo.ActiveBackend);
        }

        var payload = new JsonObject
        {
            ["mode"] = mode,
            ["loaded_path"] = loadedPath,
            ["loaded_sha256"] = loadedSha256,
            ["is_software_compiled"] = caps.IsSoftwareCompiled,
            ["has_switch"] = rawHasSwitch,
            ["switch_value"] = rawSwitchValue,
            ["desktop_switch_state"] = desktopState.SwitchState.ToString(),
            ["desktop_direct_allowed"] = desktopState.IsDirectCreationAllowed,
            ["desktop_fallback_allowed"] = desktopState.IsHostAutomaticFallbackAllowed,
            ["mobile_direct_allowed"] = mobileState.IsDirectCreationAllowed,
            ["mobile_fallback_allowed"] = mobileState.IsHostAutomaticFallbackAllowed,
            ["try_create_status"] = tryCreateStatus.ToString(),
            ["try_create_non_null"] = createdNonNull,
            ["rejected_try_create_gc_bytes"] = rejectedTryCreateGcBytes,
            ["ctor_threw_unsupported"] = ctorThrewUnsupported,
            ["ctor_status"] = ctorStatus.ToString(),
            ["offscreen_sw_failure_stage"] = offscreenSwFailureStage.ToString(),
            ["offscreen_sw_detail"] = offscreenSwDetail,
            ["offscreen_auto_backend"] = offscreenAutoBackend.ToString(),
        };
        File.WriteAllText(resultPath, payload.ToJsonString());
    }

    [Fact]
    public void SoftwareRendererPolicy_SeparateProcesses_IdenticalEngineBytes_EnforceAllSwitchStates()
    {
        string parentLoadedPath = EngineProbeLibraryLoader.ResolveLoadedLibraryCanonicalPath();
        string parentSha256 = EngineProbeLibraryLoader.ComputeSha256Hex(parentLoadedPath);

        JsonObject unset = RunChildPolicyProbe("unset");
        JsonObject enabled = RunChildPolicyProbe("true");
        JsonObject disabled = RunChildPolicyProbe("false");

        string shaUnset = unset["loaded_sha256"]!.GetValue<string>();
        string shaEnabled = enabled["loaded_sha256"]!.GetValue<string>();
        string shaDisabled = disabled["loaded_sha256"]!.GetValue<string>();

        Console.WriteLine($"[w5.1-lane-b] Parent engine:   {parentLoadedPath} ({parentSha256})");
        Console.WriteLine($"[w5.1-lane-b] Child(unset):    {unset["loaded_path"]!.GetValue<string>()} ({shaUnset})");
        Console.WriteLine($"[w5.1-lane-b] Child(true):     {enabled["loaded_path"]!.GetValue<string>()} ({shaEnabled})");
        Console.WriteLine($"[w5.1-lane-b] Child(false):    {disabled["loaded_path"]!.GetValue<string>()} ({shaDisabled})");
        output.WriteLine($"[w5.1-lane-b] Parent engine:   {parentLoadedPath} ({parentSha256})");
        output.WriteLine($"[w5.1-lane-b] Child(unset):    {unset["loaded_path"]!.GetValue<string>()} ({shaUnset})");
        output.WriteLine($"[w5.1-lane-b] Child(true):     {enabled["loaded_path"]!.GetValue<string>()} ({shaEnabled})");
        output.WriteLine($"[w5.1-lane-b] Child(false):    {disabled["loaded_path"]!.GetValue<string>()} ({shaDisabled})");

        // All processes MUST execute against byte-for-byte identical native engine bytes.
        Assert.Equal(64, parentSha256.Length);
        Assert.Equal(parentSha256, shaUnset);
        Assert.Equal(parentSha256, shaEnabled);
        Assert.Equal(parentSha256, shaDisabled);

        // QueryNativeCapabilities().IsSoftwareCompiled stays truthful (true) across all three switch states.
        Assert.True(unset["is_software_compiled"]!.GetValue<bool>());
        Assert.True(enabled["is_software_compiled"]!.GetValue<bool>());
        Assert.True(disabled["is_software_compiled"]!.GetValue<bool>());

        // Row 1: Unset -> Desktop Allowed, Mobile Disabled + Host Fallback OFF.
        Assert.False(unset["has_switch"]!.GetValue<bool>());
        Assert.Equal("Unset", unset["desktop_switch_state"]!.GetValue<string>());
        Assert.True(unset["desktop_direct_allowed"]!.GetValue<bool>());
        Assert.True(unset["desktop_fallback_allowed"]!.GetValue<bool>());
        Assert.False(unset["mobile_direct_allowed"]!.GetValue<bool>());
        Assert.False(unset["mobile_fallback_allowed"]!.GetValue<bool>());
        Assert.Equal(nameof(RaviaStatus.Ok), unset["try_create_status"]!.GetValue<string>());
        Assert.True(unset["try_create_non_null"]!.GetValue<bool>());

        // Row 2: true -> Desktop Allowed, Mobile Direct-Only + Host Fallback OFF.
        Assert.True(enabled["has_switch"]!.GetValue<bool>());
        Assert.True(enabled["switch_value"]!.GetValue<bool>());
        Assert.Equal("Enabled", enabled["desktop_switch_state"]!.GetValue<string>());
        Assert.True(enabled["desktop_direct_allowed"]!.GetValue<bool>());
        Assert.True(enabled["desktop_fallback_allowed"]!.GetValue<bool>());
        Assert.True(enabled["mobile_direct_allowed"]!.GetValue<bool>());
        Assert.False(enabled["mobile_fallback_allowed"]!.GetValue<bool>());
        Assert.Equal(nameof(RaviaStatus.Ok), enabled["try_create_status"]!.GetValue<string>());
        Assert.True(enabled["try_create_non_null"]!.GetValue<bool>());

        // Row 3: false -> Desktop Disabled (0 B GC rejection, ctor throws Unsupported, Auto still uses GPU), Mobile Disabled + Host Fallback OFF.
        Assert.True(disabled["has_switch"]!.GetValue<bool>());
        Assert.False(disabled["switch_value"]!.GetValue<bool>());
        Assert.Equal("Disabled", disabled["desktop_switch_state"]!.GetValue<string>());
        Assert.False(disabled["desktop_direct_allowed"]!.GetValue<bool>());
        Assert.False(disabled["desktop_fallback_allowed"]!.GetValue<bool>());
        Assert.False(disabled["mobile_direct_allowed"]!.GetValue<bool>());
        Assert.False(disabled["mobile_fallback_allowed"]!.GetValue<bool>());
        Assert.Equal(nameof(RaviaStatus.Unsupported), disabled["try_create_status"]!.GetValue<string>());
        Assert.False(disabled["try_create_non_null"]!.GetValue<bool>());
        Assert.Equal(0L, disabled["rejected_try_create_gc_bytes"]!.GetValue<long>());
        Assert.True(disabled["ctor_threw_unsupported"]!.GetValue<bool>());
        Assert.Equal(nameof(RaviaStatus.Unsupported), disabled["ctor_status"]!.GetValue<string>());
        Assert.Equal(nameof(RaviaRendererFailureStage.UnsupportedMode), disabled["offscreen_sw_failure_stage"]!.GetValue<string>());
        Assert.Contains("RaviaEnableSoftwareRenderer=false", disabled["offscreen_sw_detail"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("softwareCompiled=True", disabled["offscreen_sw_detail"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(nameof(RaviaRendererBackendKind.HardwareGpu), disabled["offscreen_auto_backend"]!.GetValue<string>());
    }

    private static JsonObject RunChildPolicyProbe(string mode)
    {
        string assemblyName = typeof(SoftwareRendererPolicyTests).Assembly.GetName().Name!;
        string baseDir = AppContext.BaseDirectory;
        string tempDir = Path.Combine(Path.GetTempPath(), $"ravia-sw-policy-engine-{mode}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string runtimeConfigName = assemblyName + ".runtimeconfig.json";
            LinkBaseDirectoryExceptRuntimeConfig(baseDir, tempDir, runtimeConfigName);

            string sourceRuntimeConfig = Path.Combine(baseDir, runtimeConfigName);
            WriteModifiedRuntimeConfig(sourceRuntimeConfig, Path.Combine(tempDir, runtimeConfigName), mode);

            string resultPath = Path.Combine(tempDir, "result.json");
            string testDll = Path.Combine(tempDir, assemblyName + ".dll");
            string dotnetExe = ResolveDotNetExecutable();

            var psi = new ProcessStartInfo(dotnetExe)
            {
                WorkingDirectory = tempDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("vstest");
            psi.ArgumentList.Add(testDll);
            psi.ArgumentList.Add("--TestCaseFilter:FullyQualifiedName=Ravia.Engine.Tests.SoftwareRendererPolicyTests.SoftwareRendererPolicy_ChildProcessProbe");

            SanitizeChildEnvironment(psi);
            psi.Environment[ChildModeEnv] = mode;
            psi.Environment[ChildResultPathEnv] = resultPath;

            using Process proc = Process.Start(psi)
                ?? throw new InvalidOperationException($"Failed to start child dotnet vstest process for mode '{mode}'.");
            Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(60_000))
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }

                proc.WaitForExit(5_000);
                string timedOutStdout = stdoutTask.Wait(2_000) ? stdoutTask.Result : "<unavailable>";
                string timedOutStderr = stderrTask.Wait(2_000) ? stderrTask.Result : "<unavailable>";
                Assert.Fail($"Child vstest timed out for mode '{mode}'.\nstdout:\n{timedOutStdout}\nstderr:\n{timedOutStderr}");
            }

            string stdout = stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();
            Assert.True(
                proc.ExitCode == 0,
                $"Child vstest failed (exit={proc.ExitCode}) for mode '{mode}'.\nstdout:\n{stdout}\nstderr:\n{stderr}");
            Assert.True(File.Exists(resultPath), $"Child probe did not write {resultPath}.\nstdout:\n{stdout}\nstderr:\n{stderr}");

            JsonNode? parsed = JsonNode.Parse(File.ReadAllText(resultPath));
            return Assert.IsType<JsonObject>(parsed);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private static void LinkBaseDirectoryExceptRuntimeConfig(string sourceDir, string targetDir, string excludedFileName)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(sourceDir))
        {
            string name = Path.GetFileName(entry);
            if (string.Equals(name, excludedFileName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string dst = Path.Combine(targetDir, name);
            if (Directory.Exists(entry))
            {
                try
                {
                    Directory.CreateSymbolicLink(dst, entry);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
                {
                    CopyDirectoryRecursive(entry, dst);
                }
            }
            else
            {
                try
                {
                    File.CreateSymbolicLink(dst, entry);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
                {
                    File.Copy(entry, dst, overwrite: true);
                }
            }
        }
    }

    private static void CopyDirectoryRecursive(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (string file in Directory.EnumerateFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (string subDir in Directory.EnumerateDirectories(sourceDir))
        {
            CopyDirectoryRecursive(subDir, Path.Combine(targetDir, Path.GetFileName(subDir)));
        }
    }

    private static void WriteModifiedRuntimeConfig(string sourcePath, string destinationPath, string mode)
    {
        JsonObject root = Assert.IsType<JsonObject>(JsonNode.Parse(File.ReadAllText(sourcePath)));
        JsonObject runtimeOptions = root["runtimeOptions"] as JsonObject ?? new JsonObject();
        root["runtimeOptions"] = runtimeOptions;
        JsonObject configProperties = runtimeOptions["configProperties"] as JsonObject ?? new JsonObject();
        runtimeOptions["configProperties"] = configProperties;

        if (string.Equals(mode, "unset", StringComparison.Ordinal))
        {
            _ = configProperties.Remove(RaviaSoftwareRendererPolicy.AppContextSwitchName);
        }
        else if (string.Equals(mode, "true", StringComparison.Ordinal))
        {
            configProperties[RaviaSoftwareRendererPolicy.AppContextSwitchName] = true;
        }
        else if (string.Equals(mode, "false", StringComparison.Ordinal))
        {
            configProperties[RaviaSoftwareRendererPolicy.AppContextSwitchName] = false;
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
        }

        File.WriteAllText(destinationPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string ResolveDotNetExecutable() =>
        Environment.ProcessPath is { Length: > 0 } p &&
        string.Equals(Path.GetFileNameWithoutExtension(p), "dotnet", StringComparison.OrdinalIgnoreCase)
            ? p
            : "dotnet";

    private static void SanitizeChildEnvironment(ProcessStartInfo psi)
    {
        string[] keysToRemove =
        [
            "COR_ENABLE_PROFILING",
            "CORECLR_ENABLE_PROFILING",
            "COR_PROFILER",
            "CORECLR_PROFILER",
            "COR_PROFILER_PATH",
            "CORECLR_PROFILER_PATH",
            "DOTNET_STARTUP_HOOKS",
            "RAVIA_ENGINE_PROBE_EXPECTED_PATH",
            "RAVIA_ENGINE_PROBE_EXPECTED_SHA256",
            "RAVIA_ENGINE_PROBE_EXPECTED_FLAVOR",
            "RAVIA_ENGINE_PROBE_EXPECT_ROOT_WIDTH",
        ];
        foreach (string key in keysToRemove)
        {
            _ = psi.Environment.Remove(key);
        }
    }
}
