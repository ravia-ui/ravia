using System.Buffers.Text;
using Android.Views;
using Microsoft.Win32.SafeHandles;
using Ravia.Samples.M10.Shared;

namespace Ravia.Samples.M10.Android;

/// <summary>
/// Starts the route-33 memory run without taps: <c>am start -n … --es bench helmet --es run 1 --es commit abc --ei period 250</c>,
/// a plain 2D page with <c>--es bench plain</c>, the 3D text page with <c>--es bench text</c>, the glTF page with <c>--es bench gltf</c>, or the model gallery with
/// <c>--es bench gallery</c>. The probe reads the process's own
/// proportional memory and its resident high-water mark; graphics memory is not in <c>/proc/self</c>, so the gate value
/// comes from <c>dumpsys meminfo</c> on the host.
/// </summary>
internal static class HelmetRun
{
    private static SafeFileHandle? s_rollup;
    private static SafeFileHandle? s_status;

    /// <summary>Passes the intent's options on, keeps the window's screen on and installs the probe.</summary>
    public static void Prepare(Activity activity)
    {
        string? bench = activity.Intent?.GetStringExtra("bench");
        if (bench is not ("helmet" or "plain" or "text" or "gltf" or "gallery")) return;
        System.Environment.SetEnvironmentVariable("RAVIA_M10_BENCH", bench);
        activity.Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        if (bench != "helmet") return;
        SciFiHelmet.Locate(); // unpack before the run starts, so the copy is not measured as part of the load
        System.Environment.SetEnvironmentVariable("RAVIA_BENCH_RUN", activity.Intent!.GetStringExtra("run"));
        System.Environment.SetEnvironmentVariable("RAVIA_BENCH_COMMIT", activity.Intent!.GetStringExtra("commit"));
        HelmetBench.PeriodMs = Math.Max(50, activity.Intent.GetIntExtra("period", 1000));
        HelmetBench.ResultFolder = activity.GetExternalFilesDir(null)?.AbsolutePath;
        HelmetBench.Fields = ("PSS+swap without graphics", "VmHWM (RSS)");
        s_rollup = File.OpenHandle("/proc/self/smaps_rollup");
        s_status = File.OpenHandle("/proc/self/status");
        HelmetBench.Probe = Read;
    }

    /// <summary>Reads <c>smaps_rollup</c> and <c>status</c> into a stack buffer (no managed allocation).</summary>
    private static bool Read(ref MemorySample sample)
    {
        Span<byte> buffer = stackalloc byte[4096];
        ReadOnlySpan<byte> rollup = buffer[..RandomAccess.Read(s_rollup!, buffer, 0)];
        bool read = Field(rollup, "\nPss:"u8, out ulong pss);
        read &= Field(rollup, "\nSwapPss:"u8, out sample.Compressed);
        _ = Field(rollup, "\nPss_Anon:"u8, out sample.Internal);
        sample.Footprint = pss + sample.Compressed;
        ReadOnlySpan<byte> status = buffer[..RandomAccess.Read(s_status!, buffer, 0)];
        return read & Field(status, "\nVmHWM:"u8, out sample.Peak);
    }

    /// <summary>Parses one <c>Name:   123 kB</c> line into bytes.</summary>
    private static bool Field(ReadOnlySpan<byte> text, ReadOnlySpan<byte> name, out ulong bytes)
    {
        bytes = 0;
        int at = text.IndexOf(name);
        if (at < 0 || !Utf8Parser.TryParse(text[(at + name.Length)..].TrimStart(" \t"u8), out ulong kib, out _)) return false;
        bytes = kib * 1024;
        return true;
    }
}
