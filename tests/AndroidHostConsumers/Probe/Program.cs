using System;
using System.Runtime.Versioning;
using Ravia;
using Ravia.Host.Android;

internal static class Program
{
    // These calls only compose managed registrations. No Activity, OS handles or runtime Android stubs are needed.
    [SupportedOSPlatform("android28.0")]
    private static void Main()
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create();
        builder.UseAndroidHostBridge().UseAndroidRestoration().UseAndroidBackgroundTasks().UseAndroidVideo();
        RaviaAppConfiguration config = builder.BuildConfiguration();
        if (config.Plugins.Count != 1 || config.Plugins[0] is not AndroidVideoPlugin || config.BridgeConfigurators.Count < 3 ||
            Enum.GetName(AndroidNativeViewLifecycleEvent.Resumed) != "Resumed")
        {
            throw new InvalidOperationException("Android registration or type identity changed.");
        }

        Console.WriteLine("Precompiled registration, forwarded plugin and Core lifecycle type passed.");
    }
}
