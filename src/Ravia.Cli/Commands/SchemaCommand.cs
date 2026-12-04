using System.Text.Json;

namespace Ravia.Cli.Commands;

/// <summary>Implements <c>ravia schema</c> dumping Tailwind tokens, primitives, controls, and project components.</summary>
internal static class SchemaCommand
{
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken ct)
    {
        string format = "json";
        string section = "all";
        string? projectPath = null;
        string? outFile = null;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    WriteHelp(stdout);
                    return 0;
                case "--format":
                    if (i + 1 >= args.Count)
                    {
                        await stderr.WriteLineAsync("Option '--format' requires a value ('json' or 'markdown').").ConfigureAwait(false);
                        return 2;
                    }

                    format = args[++i].Trim().ToLowerInvariant();
                    break;
                case "--section":
                    if (i + 1 >= args.Count)
                    {
                        await stderr.WriteLineAsync("Option '--section' requires a value ('all', 'tokens', 'primitives', 'controls', or 'project').").ConfigureAwait(false);
                        return 2;
                    }

                    section = args[++i].Trim().ToLowerInvariant();
                    break;
                case "-p":
                case "--project":
                    if (i + 1 >= args.Count)
                    {
                        await stderr.WriteLineAsync("Option '--project' requires a path.").ConfigureAwait(false);
                        return 2;
                    }

                    projectPath = args[++i];
                    break;
                case "-o":
                case "--out":
                    if (i + 1 >= args.Count)
                    {
                        await stderr.WriteLineAsync("Option '--out' requires a file path.").ConfigureAwait(false);
                        return 2;
                    }

                    outFile = args[++i];
                    break;
                default:
                    await stderr.WriteLineAsync($"Unknown option '{arg}' for 'ravia schema'.").ConfigureAwait(false);
                    return 2;
            }
        }

        if (format is not ("json" or "markdown"))
        {
            await stderr.WriteLineAsync($"Unsupported format '{format}' (expected 'json' or 'markdown').").ConfigureAwait(false);
            return 2;
        }

        if (section is not ("all" or "tokens" or "primitives" or "controls" or "project"))
        {
            await stderr.WriteLineAsync($"Unsupported section '{section}' (expected 'all', 'tokens', 'primitives', 'controls', or 'project').").ConfigureAwait(false);
            return 2;
        }

        if (section == "project" && string.IsNullOrWhiteSpace(projectPath))
        {
            await stderr.WriteLineAsync("Section 'project' requires '--project <path>'.").ConfigureAwait(false);
            return 2;
        }

        if (!string.IsNullOrWhiteSpace(projectPath))
        {
            string fullProj = Path.GetFullPath(projectPath);
            if (!File.Exists(fullProj) && !Directory.Exists(fullProj))
            {
                await stderr.WriteLineAsync($"Project path not found: '{projectPath}'.").ConfigureAwait(false);
                return 2;
            }
        }

        ct.ThrowIfCancellationRequested();
        RaviaSchemaDocument schema = SchemaExporter.BuildSchema(section, projectPath);
        string output = format == "markdown"
            ? SchemaExporter.FormatMarkdown(schema)
            : JsonSerializer.Serialize(schema, RaviaCliJsonContext.Default.RaviaSchemaDocument);

        if (!string.IsNullOrWhiteSpace(outFile))
        {
            string fullOut = Path.GetFullPath(outFile);
            string? dir = Path.GetDirectoryName(fullOut);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await File.WriteAllTextAsync(fullOut, output, ct).ConfigureAwait(false);
            await stdout.WriteLineAsync($"Wrote Ravia schema ({format}) to '{fullOut}'.").ConfigureAwait(false);
        }
        else
        {
            await stdout.WriteLineAsync(output).ConfigureAwait(false);
        }

        return 0;
    }

    private static void WriteHelp(TextWriter stdout)
    {
        stdout.WriteLine("Usage: ravia schema [options]");
        stdout.WriteLine("      --format <json|markdown>                      Output format (default: json)");
        stdout.WriteLine("      --section <all|tokens|primitives|controls|project>  Schema slice (default: all)");
        stdout.WriteLine("  -p, --project <path>                              Optional project dir or .csproj to scan custom components");
        stdout.WriteLine("  -o, --out <file>                                  Write output to file instead of stdout");
    }
}
