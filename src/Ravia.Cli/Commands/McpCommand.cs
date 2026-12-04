using Ravia.Diagnostics.Mcp;

namespace Ravia.Cli.Commands;

/// <summary>
/// Thin CLI wrapper around <see cref="RaviaDiagnosticsMcpServer"/> (<c>ravia mcp</c>).
/// </summary>
internal static class McpCommand
{
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args,
        Stream input,
        Stream output,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken ct)
    {
        Uri endpoint = new("ws://127.0.0.1:5921/");
        string? token = null;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    stdout.WriteLine("Usage: ravia mcp [--url <ws://127.0.0.1:5921/> | --port <5921>] [--token <bearer>]");
                    return 0;
                case "--url":
                    if (i + 1 >= args.Count || !Uri.TryCreate(args[++i], UriKind.Absolute, out Uri? parsed))
                    {
                        await stderr.WriteLineAsync("Invalid or missing --url value.").ConfigureAwait(false);
                        return 2;
                    }

                    endpoint = parsed;
                    break;
                case "--port":
                    if (i + 1 >= args.Count || !int.TryParse(args[++i], out int port) || port is < 1 or > 65535)
                    {
                        await stderr.WriteLineAsync("Invalid --port value (expected 1..65535).").ConfigureAwait(false);
                        return 2;
                    }

                    endpoint = new Uri($"ws://127.0.0.1:{port}/");
                    break;
                case "--token":
                    if (i + 1 >= args.Count)
                    {
                        await stderr.WriteLineAsync("Option '--token' requires a value.").ConfigureAwait(false);
                        return 2;
                    }

                    token = args[++i];
                    break;
                default:
                    await stderr.WriteLineAsync($"Unknown option '{arg}' for 'ravia mcp'.").ConfigureAwait(false);
                    return 2;
            }
        }

        var options = new RaviaMcpServerOptions
        {
            DiagnosticsEndpoint = endpoint,
            AuthToken = token,
        };
        return await RaviaDiagnosticsMcpServer.RunAsync(input, output, options, ct).ConfigureAwait(false);
    }
}
