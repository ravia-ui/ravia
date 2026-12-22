using Android.Content;
using Android.Content.PM;
using Ravia.Samples.M10.Shared;

namespace Ravia.Samples.M10.Android;

/// <summary>
/// Unpacks the SciFiHelmet asset once into the app's cache, because the loaders re-open byte ranges and an APK asset
/// stream cannot seek. The 9.2 MB copy lives in the cache directory, so Android may delete it when storage runs low; the
/// next start then writes it again, as it does after an app update. The file is renamed into place when complete, and a
/// partial copy left by a killed process is removed.
/// </summary>
internal static class HelmetFile
{
    private static readonly Lock s_gate = new();

    /// <summary>Returns the unpacked model's path (any thread).</summary>
    public static string Unpack(Context context)
    {
        string path = Path.Combine(context.CacheDir!.AbsolutePath, SciFiHelmet.File);
        lock (s_gate)
        {
            string partial = path + ".part";
            File.Delete(partial);
            long installed = Installed(context);
            if (File.Exists(path) && new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeMilliseconds() >= installed) return path;
            using (Stream packed = context.Assets!.Open(SciFiHelmet.File))
            using (FileStream unpacked = File.Create(partial))
            {
                packed.CopyTo(unpacked, 64 * 1024);
            }

            File.Move(partial, path, overwrite: true);
        }

        return path;
    }

    /// <summary>When the installed app was last updated (Unix ms).</summary>
    private static long Installed(Context context)
    {
        PackageManager packages = context.PackageManager!;
        string name = context.PackageName!;
        return OperatingSystem.IsAndroidVersionAtLeast(33)
            ? packages.GetPackageInfo(name, PackageManager.PackageInfoFlags.Of(0L))!.LastUpdateTime
            : packages.GetPackageInfo(name, 0)!.LastUpdateTime;
    }
}
