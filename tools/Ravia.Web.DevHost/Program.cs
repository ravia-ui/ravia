using Ravia.Web.DevHost;

if (!WebDevHostOptions.TryParse(args, Environment.GetEnvironmentVariable, out WebDevHostOptions? options, out string? error) ||
    options is null)
{
    Console.Error.WriteLine($"[Ravia.Web.DevHost] {error}");
    return 2;
}

return await WebDevHostRunner.RunAsync(options, Console.Out, Console.Error, Environment.GetEnvironmentVariable).ConfigureAwait(false);
