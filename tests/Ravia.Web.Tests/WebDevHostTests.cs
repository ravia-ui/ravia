using System.Diagnostics;
using Ravia.Web.DevHost;
using Xunit;

namespace Ravia.Web.Tests;

[Collection("WebZeroGc")]
public sealed class WebDevHostTests
{
    private static string? EmptyEnv(string _) => null;

    [Fact]
    public void TryParse_ParsesOptionsAndForwardedArgsCleanly()
    {
        string[] args =
        [
            "--wasm-app-host", "/sdk/WasmAppHost.dll",
            "--dotnet-host", "/usr/local/share/dotnet/dotnet",
            "--project-dir", "/repo/MyWebApp",
            "--launch-browser", "auto",
            "--extra-before",
            "--",
            "--use-staticwebassets",
            "--runtime-config", "/repo/bin/app.runtimeconfig.json",
        ];

        Assert.True(WebDevHostOptions.TryParse(args, EmptyEnv, out WebDevHostOptions? opts, out string? err));
        Assert.Null(err);
        Assert.NotNull(opts);
        Assert.Equal("/sdk/WasmAppHost.dll", opts.WasmAppHostPath);
        Assert.Equal("/usr/local/share/dotnet/dotnet", opts.DotnetHostPath);
        Assert.Equal("/repo/MyWebApp", opts.ProjectDirectory);
        Assert.Equal(BrowserLaunchMode.Auto, opts.LaunchBrowserMode);
        Assert.Equal(["--extra-before", "--use-staticwebassets", "--runtime-config", "/repo/bin/app.runtimeconfig.json"], opts.ForwardedArguments);
    }

    [Fact]
    public void TryParse_ValidatesRequiredArgsAndLaunchModes()
    {
        Assert.False(WebDevHostOptions.TryParse(["--launch-browser", "true"], EmptyEnv, out _, out string? missingErr));
        Assert.Contains("--wasm-app-host", missingErr, StringComparison.Ordinal);

        Assert.False(WebDevHostOptions.TryParse(["--wasm-app-host", "a.dll", "--launch-browser", "bogus"], EmptyEnv, out _, out string? modeErr));
        Assert.Contains("bogus", modeErr, StringComparison.Ordinal);

        Assert.True(WebDevHostOptions.TryParse(
            ["--wasm-app-host", "a.dll", "--launch-browser", "true"],
            static k => k == "DOTNET_HOST_PATH" ? "/custom/dotnet" : null,
            out WebDevHostOptions? alwaysOpts,
            out _));
        Assert.Equal(BrowserLaunchMode.Always, alwaysOpts!.LaunchBrowserMode);
        Assert.Equal("/custom/dotnet", alwaysOpts.DotnetHostPath);

        Assert.True(WebDevHostOptions.TryParse(
            ["--wasm-app-host", "a.dll", "--launch-browser", "false"],
            EmptyEnv,
            out WebDevHostOptions? neverOpts,
            out _));
        Assert.Equal(BrowserLaunchMode.Never, neverOpts!.LaunchBrowserMode);
        Assert.Equal("dotnet", neverOpts.DotnetHostPath);
    }

    [Fact]
    public void ShouldAutoLaunchBrowser_YieldsToWatchIdesCiAndLaunchSettingsOptOut()
    {
        Assert.True(WebDevHostOptions.ShouldAutoLaunchBrowser(BrowserLaunchMode.Auto, null, EmptyEnv));
        Assert.False(WebDevHostOptions.ShouldAutoLaunchBrowser(BrowserLaunchMode.Never, null, EmptyEnv));
        Assert.True(WebDevHostOptions.ShouldAutoLaunchBrowser(BrowserLaunchMode.Always, null, static k => k == "CI" ? "true" : null));
        Assert.False(WebDevHostOptions.ShouldAutoLaunchBrowser(BrowserLaunchMode.Always, null, static k => k == "RAVIA_NO_BROWSER" ? "1" : null));

        foreach (string suppressor in new[] { "DOTNET_WATCH", "CI", "RAVIA_NO_BROWSER" })
        {
            Assert.False(WebDevHostOptions.ShouldAutoLaunchBrowser(
                BrowserLaunchMode.Auto,
                null,
                k => k == suppressor ? "1" : null));
        }

        foreach (string ideVar in new[] { "ASPNETCORE_AUTO_RELOAD_WS_ENDPOINT", "VSAPPIDNAME", "RIDER_ORIGINAL_ASPNETCORE_URLS", "RESHARPER_HOST_PID" })
        {
            Assert.False(WebDevHostOptions.ShouldAutoLaunchBrowser(
                BrowserLaunchMode.Auto,
                null,
                k => k == ideVar ? "active" : null));
        }

        const string launchSettings = """
            {
              "profiles": {
                "Default": { "launchBrowser": true },
                "Headless": { "launchBrowser": false }
              }
            }
            """;

        Assert.True(WebDevHostOptions.ShouldAutoLaunchBrowser(
            BrowserLaunchMode.Auto,
            "/app",
            static k => k == "DOTNET_LAUNCH_PROFILE" ? "Default" : null,
            _ => launchSettings));

        Assert.False(WebDevHostOptions.ShouldAutoLaunchBrowser(
            BrowserLaunchMode.Auto,
            "/app",
            static k => k == "DOTNET_LAUNCH_PROFILE" ? "Headless" : null,
            _ => launchSettings));

        // Malformed JSON degrades safely to default auto-launch.
        Assert.False(WebDevHostOptions.TryReadLaunchBrowserSetting("{invalid", null, out _));
        Assert.False(WebDevHostOptions.TryReadLaunchBrowserSetting("{}", null, out _));

        // Real disk Properties/launchSettings.json read (covers TryReadFileSafe + first-profile fallback).
        string tempDir = Path.Combine(Path.GetTempPath(), $"ravia-devhost-{Guid.NewGuid():N}");
        try
        {
            string propsDir = Path.Combine(tempDir, "Properties");
            Directory.CreateDirectory(propsDir);
            File.WriteAllText(Path.Combine(propsDir, "launchSettings.json"), """{ "profiles": { "Solo": { "launchBrowser": false } } }""");
            Assert.False(WebDevHostOptions.ShouldAutoLaunchBrowser(BrowserLaunchMode.Auto, tempDir, EmptyEnv));
            Assert.True(WebDevHostOptions.ShouldAutoLaunchBrowser(BrowserLaunchMode.Auto, Path.Combine(tempDir, "missing"), EmptyEnv));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ProcessHostOutputLine_TranslatesAppUrlToNowListeningAndLaunchesOnce()
    {
        using var stdout = new StringWriter();
        var launched = new List<string>();
        bool alreadyLaunched = false;

        WebDevHostRunner.ProcessHostOutputLine("WasmAppHost starting...", stdout, shouldLaunchBrowser: true, ref alreadyLaunched, launched.Add);
        Assert.False(alreadyLaunched);
        Assert.Empty(launched);

        WebDevHostRunner.ProcessHostOutputLine("App url: http://127.0.0.1:5177/", stdout, shouldLaunchBrowser: true, ref alreadyLaunched, launched.Add);
        Assert.True(alreadyLaunched);
        Assert.Equal(["http://127.0.0.1:5177/"], launched);

        // Second URL line must NOT double-open the browser.
        WebDevHostRunner.ProcessHostOutputLine("Now listening on: https://127.0.0.1:5178/", stdout, shouldLaunchBrowser: true, ref alreadyLaunched, launched.Add);
        Assert.Single(launched);

        string output = stdout.ToString();
        Assert.Contains("App url: http://127.0.0.1:5177/", output, StringComparison.Ordinal);
        Assert.Contains("Now listening on: http://127.0.0.1:5177/", output, StringComparison.Ordinal);
    }

    [Fact]
    public void TryExtractListeningUrl_AndBrowserStartInfo_EnforceSafeHttpSchemes()
    {
        Assert.True(WebDevHostRunner.TryExtractListeningUrl("App url: http://127.0.0.1:5177/ extra", out string url1, out bool isApp1));
        Assert.Equal("http://127.0.0.1:5177/", url1);
        Assert.True(isApp1);

        Assert.True(WebDevHostRunner.TryExtractListeningUrl("Now listening on: https://localhost:7001", out string url2, out bool isApp2));
        Assert.Equal("https://localhost:7001", url2);
        Assert.False(isApp2);

        Assert.False(WebDevHostRunner.TryExtractListeningUrl("App url: file:///etc/passwd", out _, out _));
        Assert.False(WebDevHostRunner.TryExtractListeningUrl("App url: javascript:alert(1)", out _, out _));
        Assert.False(WebDevHostRunner.TryExtractListeningUrl(null, out _, out _));

        ProcessStartInfo? macPsi = WebDevHostRunner.CreateBrowserLaunchStartInfo("http://127.0.0.1:5177/", isMacOs: true, isWindows: false, isLinux: false);
        Assert.NotNull(macPsi);
        Assert.Equal("open", macPsi.FileName);
        Assert.False(macPsi.UseShellExecute);
        Assert.Equal(["http://127.0.0.1:5177/"], macPsi.ArgumentList);

        ProcessStartInfo? winPsi = WebDevHostRunner.CreateBrowserLaunchStartInfo("http://127.0.0.1:5177/", isMacOs: false, isWindows: true, isLinux: false);
        Assert.NotNull(winPsi);
        Assert.Equal("http://127.0.0.1:5177/", winPsi.FileName);
        Assert.True(winPsi.UseShellExecute);

        ProcessStartInfo? linuxPsi = WebDevHostRunner.CreateBrowserLaunchStartInfo("http://127.0.0.1:5177/", isMacOs: false, isWindows: false, isLinux: true);
        Assert.NotNull(linuxPsi);
        Assert.Equal("xdg-open", linuxPsi.FileName);
        Assert.Equal(["http://127.0.0.1:5177/"], linuxPsi.ArgumentList);

        Assert.Null(WebDevHostRunner.CreateBrowserLaunchStartInfo("file:///tmp/evil", isMacOs: true, isWindows: false, isLinux: false));
        Assert.Null(WebDevHostRunner.CreateBrowserLaunchStartInfo("http://127.0.0.1:5177/", isMacOs: false, isWindows: false, isLinux: false));
    }

    [Fact]
    public async Task CreateWasmHostStartInfo_AndRunAsyncMissingHost_BehaveCleanly()
    {
        var opts = new WebDevHostOptions
        {
            WasmAppHostPath = "/nonexistent/WasmAppHost.dll",
            DotnetHostPath = "/usr/local/share/dotnet/dotnet",
            ForwardedArguments = ["--use-staticwebassets", "--runtime-config", "app.runtimeconfig.json"],
        };

        ProcessStartInfo psi = WebDevHostRunner.CreateWasmHostStartInfo(opts);
        Assert.Equal("/usr/local/share/dotnet/dotnet", psi.FileName);
        Assert.Equal(["exec", "/nonexistent/WasmAppHost.dll", "--use-staticwebassets", "--runtime-config", "app.runtimeconfig.json"], psi.ArgumentList);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exit = await WebDevHostRunner.RunAsync(opts, stdout, stderr, EmptyEnv);
        Assert.Equal(1, exit);
        Assert.Contains("WasmAppHost.dll not found", stderr.ToString(), StringComparison.Ordinal);

        // Live subprocess relay test: run Ravia.Web.DevHost.dll itself as child with invalid args -> exits cleanly with code 2 & relays stderr.
        string devHostDll = typeof(WebDevHostRunner).Assembly.Location;
        var liveOpts = new WebDevHostOptions
        {
            WasmAppHostPath = devHostDll,
            DotnetHostPath = "dotnet",
            LaunchBrowserMode = BrowserLaunchMode.Never,
            ForwardedArguments = ["--launch-browser", "invalid"],
        };
        using var liveOut = new StringWriter();
        using var liveErr = new StringWriter();
        int liveExit = await WebDevHostRunner.RunAsync(liveOpts, liveOut, liveErr, EmptyEnv, _ => { });
        Assert.Equal(2, liveExit);
        Assert.Contains("Invalid --launch-browser", liveErr.ToString(), StringComparison.Ordinal);
    }
}
