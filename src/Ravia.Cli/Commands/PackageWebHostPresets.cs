using System.Text;
using System.Text.Json;

namespace Ravia.Cli.Commands;

/// <summary>
/// Deterministic static-host configuration generators for <c>ravia package web</c> covering
/// Cloudflare Pages / Netlify (<c>_headers</c> + <c>_redirects</c>), Vercel (<c>vercel.json</c>),
/// Azure Static Web Apps (<c>staticwebapp.config.json</c>), and Nginx (<c>nginx-ravia-web.conf</c>).
/// </summary>
internal static class PackageWebHostPresets
{
    private static readonly UTF8Encoding s_utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    internal static readonly HashSet<string> HostConfigFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "_headers",
        "_redirects",
        "vercel.json",
        "staticwebapp.config.json",
        "nginx-ravia-web.conf",
    };

    public static bool TryParsePresets(
        IReadOnlyList<string> rawTokens,
        bool coopCoepEnabled,
        out List<string> normalizedPresets,
        out string? error)
    {
        normalizedPresets = new List<string>();
        error = null;

        if (rawTokens.Count == 0)
        {
            if (coopCoepEnabled)
            {
                normalizedPresets.AddRange(["cloudflare", "vercel", "azure", "nginx"]);
            }

            return true;
        }

        bool sawNone = false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < rawTokens.Count; i++)
        {
            string[] parts = rawTokens[i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (int p = 0; p < parts.Length; p++)
            {
                string token = parts[p].ToLowerInvariant();
                switch (token)
                {
                    case "none":
                        sawNone = true;
                        break;
                    case "all":
                        foreach (string preset in new[] { "cloudflare", "vercel", "azure", "nginx" })
                        {
                            if (seen.Add(preset))
                            {
                                normalizedPresets.Add(preset);
                            }
                        }

                        break;
                    case "cloudflare":
                    case "netlify":
                        if (seen.Add("cloudflare"))
                        {
                            normalizedPresets.Add("cloudflare");
                        }

                        break;
                    case "vercel":
                    case "azure":
                    case "nginx":
                        if (seen.Add(token))
                        {
                            normalizedPresets.Add(token);
                        }

                        break;
                    default:
                        error = $"Unknown --host-preset value '{parts[p]}'. Expected all, none, cloudflare, netlify, vercel, azure, or nginx.";
                        return false;
                }
            }
        }

        if (sawNone && normalizedPresets.Count > 0)
        {
            error = "Cannot combine '--host-preset none' with concrete host presets.";
            return false;
        }

        return true;
    }

    public static List<string> WritePresets(
        string stagingDir,
        IReadOnlyList<string> presets,
        string baseHref,
        bool coopCoepEnabled,
        string coepPolicy)
    {
        var emitted = new List<string>();
        for (int i = 0; i < presets.Count; i++)
        {
            switch (presets[i])
            {
                case "cloudflare":
                    WriteFile(Path.Combine(stagingDir, "_headers"), BuildCloudflareHeaders(baseHref, coopCoepEnabled, coepPolicy));
                    WriteFile(Path.Combine(stagingDir, "_redirects"), BuildCloudflareRedirects(baseHref));
                    emitted.Add("_headers");
                    emitted.Add("_redirects");
                    break;
                case "vercel":
                    WriteFile(Path.Combine(stagingDir, "vercel.json"), BuildVercelJson(baseHref, coopCoepEnabled, coepPolicy));
                    emitted.Add("vercel.json");
                    break;
                case "azure":
                    WriteFile(Path.Combine(stagingDir, "staticwebapp.config.json"), BuildAzureStaticWebAppJson(baseHref, coopCoepEnabled, coepPolicy));
                    emitted.Add("staticwebapp.config.json");
                    break;
                case "nginx":
                    WriteFile(Path.Combine(stagingDir, "nginx-ravia-web.conf"), BuildNginxConf(baseHref, coopCoepEnabled, coepPolicy));
                    emitted.Add("nginx-ravia-web.conf");
                    break;
            }
        }

        return emitted;
    }

    private static string BuildCloudflareHeaders(string baseHref, bool coopCoep, string coepPolicy)
    {
        string prefix = baseHref == "/" ? string.Empty : baseHref.TrimEnd('/');
        var sb = new StringBuilder(512);
        sb.Append(prefix).AppendLine("/*");
        sb.AppendLine("  X-Content-Type-Options: nosniff");
        if (coopCoep)
        {
            sb.AppendLine("  Cross-Origin-Opener-Policy: same-origin");
            sb.Append("  Cross-Origin-Embedder-Policy: ").AppendLine(coepPolicy);
        }

        sb.AppendLine();
        sb.Append(prefix).AppendLine("/_framework/*");
        sb.AppendLine("  Cache-Control: public, max-age=31536000, immutable");
        sb.AppendLine();
        sb.Append(prefix).AppendLine("/index.html");
        sb.AppendLine("  Cache-Control: no-cache");
        sb.AppendLine();
        sb.Append(prefix).AppendLine("/sw.js");
        sb.AppendLine("  Cache-Control: no-cache");
        return sb.ToString();
    }

    private static string BuildCloudflareRedirects(string baseHref)
    {
        string prefix = baseHref == "/" ? string.Empty : baseHref.TrimEnd('/');
        var sb = new StringBuilder(256);
        sb.Append(prefix).Append("/_framework/* ").Append(prefix).AppendLine("/_framework/:splat 200");
        sb.Append(prefix).Append("/_content/* ").Append(prefix).AppendLine("/_content/:splat 200");
        sb.Append(prefix).Append("/* ").Append(prefix).AppendLine("/index.html 200");
        return sb.ToString();
    }

    private static string BuildVercelJson(string baseHref, bool coopCoep, string coepPolicy)
    {
        string prefix = baseHref == "/" ? string.Empty : baseHref.TrimEnd('/');
        using var ms = new MemoryStream(1024);
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteStartArray("headers");

            w.WriteStartObject();
            w.WriteString("source", $"{prefix}/(.*)");
            w.WriteStartArray("headers");
            WriteKvHeader(w, "X-Content-Type-Options", "nosniff");
            if (coopCoep)
            {
                WriteKvHeader(w, "Cross-Origin-Opener-Policy", "same-origin");
                WriteKvHeader(w, "Cross-Origin-Embedder-Policy", coepPolicy);
            }

            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteStartObject();
            w.WriteString("source", $"{prefix}/_framework/(.*)");
            w.WriteStartArray("headers");
            WriteKvHeader(w, "Cache-Control", "public, max-age=31536000, immutable");
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteStartObject();
            w.WriteString("source", $"{prefix}/(index\\.html|sw\\.js)");
            w.WriteStartArray("headers");
            WriteKvHeader(w, "Cache-Control", "no-cache");
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteEndArray();

            w.WriteStartArray("rewrites");
            w.WriteStartObject();
            w.WriteString("source", $"{prefix}/((?!_framework/|_content/|assets/|favicon\\.svg|manifest\\.webmanifest|sw\\.js).*)");
            w.WriteString("destination", $"{prefix}/index.html");
            w.WriteEndObject();
            w.WriteEndArray();

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray()) + "\n";
    }

    private static string BuildAzureStaticWebAppJson(string baseHref, bool coopCoep, string coepPolicy)
    {
        string prefix = baseHref == "/" ? string.Empty : baseHref.TrimEnd('/');
        using var ms = new MemoryStream(1024);
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();

            w.WriteStartObject("navigationFallback");
            w.WriteString("rewrite", $"{prefix}/index.html");
            w.WriteStartArray("exclude");
            w.WriteStringValue($"{prefix}/_framework/*");
            w.WriteStringValue($"{prefix}/_content/*");
            w.WriteStringValue($"{prefix}/assets/*");
            w.WriteStringValue("*.{wasm,js,mjs,css,svg,png,jpg,jpeg,webp,ico,woff2,ttf,webmanifest,wgsl,json,br,gz}");
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteStartObject("mimeTypes");
            w.WriteString(".wasm", "application/wasm");
            w.WriteString(".wgsl", "text/plain");
            w.WriteString(".webmanifest", "application/manifest+json");
            w.WriteEndObject();

            w.WriteStartObject("globalHeaders");
            w.WriteString("X-Content-Type-Options", "nosniff");
            if (coopCoep)
            {
                w.WriteString("Cross-Origin-Opener-Policy", "same-origin");
                w.WriteString("Cross-Origin-Embedder-Policy", coepPolicy);
            }

            w.WriteEndObject();

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray()) + "\n";
    }

    private static string BuildNginxConf(string baseHref, bool coopCoep, string coepPolicy)
    {
        string loc = baseHref;
        string prefix = baseHref == "/" ? string.Empty : baseHref.TrimEnd('/');
        var sb = new StringBuilder(768);
        sb.AppendLine("# Ravia UI WebAssembly static hosting configuration (include inside server { ... })");
        sb.AppendLine("include mime.types;");
        sb.AppendLine("types {");
        sb.AppendLine("    application/wasm wasm;");
        sb.AppendLine("    text/plain wgsl;");
        sb.AppendLine("    application/manifest+json webmanifest;");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.Append("location ").Append(loc).AppendLine(" {");
        sb.AppendLine("    gzip_static on;");
        sb.AppendLine("    # Requires ngx_brotli: brotli_static on;");
        sb.AppendLine("    add_header X-Content-Type-Options \"nosniff\" always;");
        if (coopCoep)
        {
            sb.AppendLine("    add_header Cross-Origin-Opener-Policy \"same-origin\" always;");
            sb.Append("    add_header Cross-Origin-Embedder-Policy \"").Append(coepPolicy).AppendLine("\" always;");
        }

        sb.Append("    try_files $uri $uri/ ").Append(prefix).AppendLine("/index.html;");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.Append("location ^~ ").Append(prefix).AppendLine("/_framework/ {");
        sb.AppendLine("    gzip_static on;");
        sb.AppendLine("    add_header Cache-Control \"public, max-age=31536000, immutable\" always;");
        sb.AppendLine("    add_header X-Content-Type-Options \"nosniff\" always;");
        if (coopCoep)
        {
            sb.AppendLine("    add_header Cross-Origin-Opener-Policy \"same-origin\" always;");
            sb.Append("    add_header Cross-Origin-Embedder-Policy \"").Append(coepPolicy).AppendLine("\" always;");
        }

        sb.AppendLine("    try_files $uri =404;");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static void WriteKvHeader(Utf8JsonWriter w, string key, string value)
    {
        w.WriteStartObject();
        w.WriteString("key", key);
        w.WriteString("value", value);
        w.WriteEndObject();
    }

    private static void WriteFile(string path, string content) =>
        File.WriteAllText(path, content.Replace("\r\n", "\n", StringComparison.Ordinal), s_utf8NoBom);
}
