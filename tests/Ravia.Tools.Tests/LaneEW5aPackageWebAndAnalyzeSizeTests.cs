using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Ravia.Cli;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Lane E5a (<c>M12e.1</c>) Must-Fail #6 and #7 tests covering:
/// <c>ravia package web</c> (post-mutation Brotli/Gzip freshness, <c>--pwa</c>, <c>--base-href</c>,
/// <c>--coop-coep</c>, <c>--coep credentialless</c>, <c>--host-preset all</c>, deterministic manifest,
/// <c>--dry-run --json</c>) and <c>ravia analyze-size --web</c> (<c>dist/</c> &amp; <c>AppBundle</c> discovery,
/// transfer sizes, hints, and exit-1 CI budget gate).
/// </summary>
public sealed class LaneEW5aPackageWebAndAnalyzeSizeTests
{
    // -----------------------------------------------------------------------
    // Must-Fail #6: ravia package web Post-Mutation Compression, PWA & Presets
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW5a_PackageWeb_PostMutationCompression_PwaBaseHrefAndCoopCoepPresets()
    {
        using var tmp = new TempDir();
        string pubWwwroot = Path.Combine(tmp.Root, "published", "wwwroot");
        string frameworkDir = Path.Combine(pubWwwroot, "_framework");
        string contentDir = Path.Combine(pubWwwroot, "_content", "Ravia.Web");
        Directory.CreateDirectory(frameworkDir);
        Directory.CreateDirectory(contentDir);

        string indexHtmlPath = Path.Combine(pubWwwroot, "index.html");
        string rawIndexHtml = """
            <!DOCTYPE html>
            <html lang="en">
            <head>
                <meta charset="utf-8" />
                <base href="/" />
                <title>NotesWeb</title>
            </head>
            <body>
                <div id="app"></div>
                <script type="module" src="./main.js"></script>
            </body>
            </html>
            """;
        File.WriteAllText(indexHtmlPath, rawIndexHtml, new UTF8Encoding(false));

        // Seed a deliberately STALE pre-existing index.html.br & index.html.gz to prove Bundler refreshes them AFTER mutation!
        WriteBrotli(indexHtmlPath + ".br", "STALE_PRE_REWRITE_HTML");
        WriteGzip(indexHtmlPath + ".gz", "STALE_PRE_REWRITE_HTML");

        File.WriteAllText(Path.Combine(pubWwwroot, "main.js"), new string('a', 1024), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(pubWwwroot, "favicon.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 16 16\"><circle cx=\"8\" cy=\"8\" r=\"7\"/></svg>", new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(frameworkDir, "dotnet.native.wasm"), CreateRepeatingBytes(8192, 0x42));
        File.WriteAllText(Path.Combine(frameworkDir, "dotnet.js"), new string('j', 2048), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(contentDir, "ravia-web.css"), ":root { --ravia-accent: #34d399; }\n" + new string(' ', 512), new UTF8Encoding(false));

        string outDir1 = Path.Combine(tmp.Root, "dist1");
        string outDir2 = Path.Combine(tmp.Root, "dist2");
        string dryOutDir = Path.Combine(tmp.Root, "dist-dry");

        // 1. Dry-run writes 0 files.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--publish-dir", pubWwwroot, "--output", dryOutDir, "--pwa", "--coop-coep", "--host-preset", "all", "--dry-run", "--json"],
                stdout, stderr);
            Assert.Equal(0, exit);
            Assert.False(Directory.Exists(dryOutDir));
            using JsonDocument dryDoc = JsonDocument.Parse(stdout.ToString());
            Assert.True(dryDoc.RootElement.GetProperty("dryRun").GetBoolean());
        }

        // 2. Full package with --pwa --coop-coep --coep credentialless --host-preset all --base-href /app/ --json.
        string swCache1;
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--publish-dir", pubWwwroot, "--output", outDir1, "--pwa", "--pwa-name", "Notes PWA", "--coop-coep", "--coep", "credentialless", "--host-preset", "all", "--base-href", "/app/", "--json"],
                stdout, stderr);
            Assert.Equal(0, exit);

            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            JsonElement root = doc.RootElement;
            Assert.Equal("/app/", root.GetProperty("baseHref").GetString());
            Assert.True(root.GetProperty("pwaEnabled").GetBoolean());
            Assert.True(root.GetProperty("coopCoepEnabled").GetBoolean());
            Assert.Equal("credentialless", root.GetProperty("coepPolicy").GetString());
            swCache1 = root.GetProperty("serviceWorkerCacheName").GetString()!;
            Assert.StartsWith("ravia-precache-", swCache1, StringComparison.Ordinal);

            // Decompress index.html.br and index.html.gz -> MUST match rewritten HTML (NEVER stale)!
            string finalIndexHtml = File.ReadAllText(Path.Combine(outDir1, "index.html"));
            Assert.Contains("<base href=\"/app/\" />", finalIndexHtml, StringComparison.Ordinal);
            Assert.Contains("manifest.webmanifest", finalIndexHtml, StringComparison.Ordinal);
            Assert.Contains("new URL('sw.js', document.baseURI)", finalIndexHtml, StringComparison.Ordinal);

            string decompressedBr = ReadBrotliText(Path.Combine(outDir1, "index.html.br"));
            string decompressedGz = ReadGzipText(Path.Combine(outDir1, "index.html.gz"));
            Assert.Equal(finalIndexHtml, decompressedBr);
            Assert.Equal(finalIndexHtml, decompressedGz);
            Assert.DoesNotContain("STALE_PRE_REWRITE_HTML", decompressedBr, StringComparison.Ordinal);

            // manifest.webmanifest uses "./" relative start_url & scope.
            using JsonDocument manDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir1, "manifest.webmanifest")));
            Assert.Equal("./", manDoc.RootElement.GetProperty("start_url").GetString());
            Assert.Equal("./", manDoc.RootElement.GetProperty("scope").GetString());
            Assert.Equal("Notes PWA", manDoc.RootElement.GetProperty("name").GetString());

            // All 5 static host config files present with COOP + COEP: credentialless & staticwebapp exclusions.
            string headers = File.ReadAllText(Path.Combine(outDir1, "_headers"));
            Assert.Contains("Cross-Origin-Opener-Policy: same-origin", headers, StringComparison.Ordinal);
            Assert.Contains("Cross-Origin-Embedder-Policy: credentialless", headers, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(outDir1, "_redirects")));
            Assert.Contains("credentialless", File.ReadAllText(Path.Combine(outDir1, "vercel.json")), StringComparison.Ordinal);
            string nginxConf = File.ReadAllText(Path.Combine(outDir1, "nginx-ravia-web.conf"));
            Assert.Contains("credentialless", nginxConf, StringComparison.Ordinal);
            int includeIdx = nginxConf.IndexOf("include mime.types;", StringComparison.Ordinal);
            int typesIdx = nginxConf.IndexOf("types {", StringComparison.Ordinal);
            Assert.True(includeIdx >= 0 && typesIdx > includeIdx);
            int fwLocIdx = nginxConf.IndexOf("location ^~ /app/_framework/", StringComparison.Ordinal);
            Assert.True(fwLocIdx > 0);
            Assert.Contains("add_header X-Content-Type-Options \"nosniff\" always;", nginxConf[fwLocIdx..], StringComparison.Ordinal);

            // Manifest asset count & totalRawBytes exclude host config files and match analyze-size --web.
            using (JsonDocument manifestDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(outDir1, "ravia-web-manifest.json"))))
            {
                string[] manifestPaths = manifestDoc.RootElement.GetProperty("assets").EnumerateArray()
                    .Select(static e => e.GetProperty("relativePath").GetString()!).ToArray();
                Assert.DoesNotContain("_headers", manifestPaths);
                Assert.DoesNotContain("vercel.json", manifestPaths);
                Assert.DoesNotContain("nginx-ravia-web.conf", manifestPaths);

                using var azOut = new StringWriter();
                using var azErr = new StringWriter();
                int azExit = await RaviaCliApp.RunAsync(["analyze-size", "--web", outDir1, "--json"], azOut, azErr);
                Assert.Equal(0, azExit);
                using JsonDocument azDoc = JsonDocument.Parse(azOut.ToString());
                Assert.Equal(
                    manifestDoc.RootElement.GetProperty("totalRawBytes").GetInt64(),
                    azDoc.RootElement.GetProperty("totalRawBytes").GetInt64());
            }

            string azureJson = File.ReadAllText(Path.Combine(outDir1, "staticwebapp.config.json"));
            Assert.Contains("/app/_framework/*", azureJson, StringComparison.Ordinal);
            Assert.Contains("/app/_content/*", azureJson, StringComparison.Ordinal);
            Assert.Contains("credentialless", azureJson, StringComparison.Ordinal);

            // Host configs must NOT get .br/.gz sidecars.
            Assert.False(File.Exists(Path.Combine(outDir1, "_headers.br")));
            Assert.False(File.Exists(Path.Combine(outDir1, "vercel.json.br")));
        }

        // 3. Re-packaging into outDir2 yields byte-for-byte identical sw.js cache key & deterministic manifest.
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--publish-dir", pubWwwroot, "--output", outDir2, "--pwa", "--pwa-name", "Notes PWA", "--coop-coep", "--coep", "credentialless", "--host-preset", "all", "--base-href", "/app/", "--json"],
                stdout, stderr);
            Assert.Equal(0, exit);
            using JsonDocument doc2 = JsonDocument.Parse(stdout.ToString());
            Assert.Equal(swCache1, doc2.RootElement.GetProperty("serviceWorkerCacheName").GetString());
            Assert.Equal(
                File.ReadAllText(Path.Combine(outDir1, "ravia-web-manifest.json")),
                File.ReadAllText(Path.Combine(outDir2, "ravia-web-manifest.json")));
        }

        // 4. Unsafe --output (filesystem root, project dir, or strict ancestor of publish-dir) -> exit 2!
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exitParent = await RaviaCliApp.RunAsync(
                ["package", "web", "--publish-dir", pubWwwroot, "--output", Directory.GetParent(pubWwwroot)!.FullName],
                stdout, stderr);
            Assert.Equal(2, exitParent);

            int exitRoot = await RaviaCliApp.RunAsync(
                ["package", "web", "--publish-dir", pubWwwroot, "--output", Path.GetPathRoot(pubWwwroot)!],
                stdout, stderr);
            Assert.Equal(2, exitRoot);
        }

        // 5. --no-compress strips pre-existing .br/.gz sidecars from --publish-dir and passes -p:CompressionEnabled=false on publish.
        {
            string noCompOut = Path.Combine(tmp.Root, "dist-nocomp");
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(
                ["package", "web", "--publish-dir", pubWwwroot, "--output", noCompOut, "--no-compress", "--json"],
                stdout, stderr);
            Assert.Equal(0, exit);
            Assert.Empty(Directory.GetFiles(noCompOut, "*.br", SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFiles(noCompOut, "*.gz", SearchOption.AllDirectories));

            string fakeWebProj = Path.Combine(tmp.Root, "FakeWeb", "FakeWeb.csproj");
            Directory.CreateDirectory(Path.GetDirectoryName(fakeWebProj)!);
            File.WriteAllText(
                fakeWebProj,
                """
                <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
                  </PropertyGroup>
                </Project>
                """);
            using var dryOut = new StringWriter();
            using var dryErr = new StringWriter();
            int dryExit = await RaviaCliApp.RunAsync(
                ["package", "web", "--project", fakeWebProj, "--no-compress", "--dry-run", "--json"],
                dryOut, dryErr);
            Assert.Equal(0, dryExit);
            Assert.Contains("-p:CompressionEnabled=false", dryOut.ToString(), StringComparison.Ordinal);

            // Project dir itself as --output -> exit 2!
            int projSelfExit = await RaviaCliApp.RunAsync(
                ["package", "web", "--project", fakeWebProj, "--output", Path.GetDirectoryName(fakeWebProj)!, "--dry-run"],
                dryOut, dryErr);
            Assert.Equal(2, projSelfExit);
        }
    }

    // -----------------------------------------------------------------------
    // Must-Fail #7: ravia analyze-size --web (Discovery, Hints & Budget Gate)
    // -----------------------------------------------------------------------

    [Fact]
    public async Task LaneEW5a_AnalyzeSizeWeb_PublishAndAppBundleDiscovery_HintsAndBudgetGate()
    {
        using var tmp = new TempDir();

        // Build a synthetic Web project with Release AppBundle output (probing browser-wasm/AppBundle!).
        string webCsproj = Path.Combine(tmp.Root, "Demo.Web", "Demo.Web.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(webCsproj)!);
        File.WriteAllText(
            webCsproj,
            """
            <Project Sdk="Microsoft.NET.Sdk.WebAssembly">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
                <AssemblyName>Demo.Web</AssemblyName>
              </PropertyGroup>
            </Project>
            """);

        string appBundleDir = Path.Combine(tmp.Root, "Demo.Web", "bin", "Release", "net11.0", "browser-wasm", "AppBundle");
        string fwDir = Path.Combine(appBundleDir, "_framework");
        string webGpuContentDir = Path.Combine(appBundleDir, "_content", "Ravia.WebGpu");
        Directory.CreateDirectory(fwDir);
        Directory.CreateDirectory(webGpuContentDir);

        // Include random incompressible data (~40 KiB) so Brotli size is > 32 KiB for budget gate testing,
        // plus icudt_full.dat (>= 256 KiB), a .pdb file, and Ravia.WebGpu asset to verify all hints!
        byte[] pseudoRandom = new byte[40 * 1024];
        new Random(12345).NextBytes(pseudoRandom);
        File.WriteAllBytes(Path.Combine(fwDir, "dotnet.native.wasm"), pseudoRandom);
        File.WriteAllBytes(Path.Combine(fwDir, "icudt_full.dat"), CreateRepeatingBytes(300 * 1024, 0x33));
        File.WriteAllBytes(Path.Combine(fwDir, "Ravia.Web.wasm"), CreateRepeatingBytes(16 * 1024, 0x21));
        File.WriteAllBytes(Path.Combine(fwDir, "Demo.Web.pdb"), CreateRepeatingBytes(4 * 1024, 0x11));
        File.WriteAllText(Path.Combine(webGpuContentDir, "ravia-webgpu.js"), "export function init() {}", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(appBundleDir, "index.html"), "<html></html>", new UTF8Encoding(false));

        // 1. Auto-detect Web mode directly from Demo.Web.csproj -> resolves bin/Release/net11.0/browser-wasm/AppBundle!
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["analyze-size", webCsproj, "--json"], stdout, stderr);
            Assert.Equal(0, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            JsonElement root = doc.RootElement;
            Assert.Equal(Path.GetFullPath(appBundleDir), Path.GetFullPath(root.GetProperty("bundleRoot").GetString()!));
            Assert.False(root.GetProperty("budgetExceeded").GetBoolean());
            Assert.True(root.GetProperty("totalRawBytes").GetInt64() > 350_000);
            Assert.True(root.GetProperty("totalBrotliBytes").GetInt64() > 30_000);

            string[] hints = root.GetProperty("hints").EnumerateArray().Select(static e => e.GetString()!).ToArray();
            Assert.Contains(hints, static h => h.Contains("ravia package web", StringComparison.Ordinal));
            Assert.Contains(hints, static h => h.Contains(".pdb", StringComparison.Ordinal));
            Assert.Contains(hints, static h => h.Contains("InvariantGlobalization", StringComparison.Ordinal));
            Assert.Contains(hints, static h => h.Contains("Ravia.WebGpu", StringComparison.Ordinal));
        }

        // 2. Exceeding --max-brotli-kb fails CI gate with exit code 1 & budgetExceeded == true!
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["analyze-size", "--web", appBundleDir, "--max-brotli-kb", "10", "--json"], stdout, stderr);
            Assert.Equal(1, exit);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.True(doc.RootElement.GetProperty("budgetExceeded").GetBoolean());
            Assert.Equal(1, doc.RootElement.GetProperty("exitCode").GetInt32());
        }

        // 3. Exceeding --max-raw-kb also fails with exit code 1!
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await RaviaCliApp.RunAsync(["analyze-size", "--web", appBundleDir, "--max-raw-kb", "100"], stdout, stderr);
            Assert.Equal(1, exit);
            Assert.Contains("BUDGET EXCEEDED", stdout.ToString(), StringComparison.Ordinal);
        }
    }

    private static byte[] CreateRepeatingBytes(int len, byte seed)
    {
        byte[] data = new byte[len];
        for (int i = 0; i < len; i++)
        {
            data[i] = (byte)(seed + (i % 13));
        }

        return data;
    }

    private static void WriteBrotli(string path, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        using FileStream fs = File.Create(path);
        using var br = new BrotliStream(fs, CompressionLevel.Fastest);
        br.Write(bytes, 0, bytes.Length);
    }

    private static void WriteGzip(string path, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        using FileStream fs = File.Create(path);
        using var gz = new GZipStream(fs, CompressionLevel.Fastest);
        gz.Write(bytes, 0, bytes.Length);
    }

    private static string ReadBrotliText(string path)
    {
        using FileStream fs = File.OpenRead(path);
        using var br = new BrotliStream(fs, CompressionMode.Decompress);
        using var sr = new StreamReader(br, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    private static string ReadGzipText(string path)
    {
        using FileStream fs = File.OpenRead(path);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        using var sr = new StreamReader(gz, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    private sealed class TempDir : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"ravia-e5a-pkg-{Guid.NewGuid():N}");
        public TempDir() => Directory.CreateDirectory(Root);
        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                try { Directory.Delete(Root, recursive: true); } catch { }
            }
        }
    }
}
