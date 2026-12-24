namespace Acme.ExternalConsumer;

internal static class Program
{
    public static async Task<int> Main()
    {
        await ScannerConsumerScenarios.RunAllAsync();
        PortableAndViewportScenarios.RunAll();
        VideoAdapterConsumerScenarios.RunAll();
        Console.WriteLine("M9C2_EXTERNAL_CONSUMER_PASS");
        return 0;
    }
}
