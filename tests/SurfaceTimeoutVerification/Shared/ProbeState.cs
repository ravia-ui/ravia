namespace Ravia.Verification.Timeout;

internal sealed class ProbeState
{
    internal int Presses, Inputs, Changes, Focuses, Blurs, NativeHits, ViewportFrames;
    internal int ChangedBytes, SubmittedBytes, Submits;
    internal bool Blocked;
#if TIMEOUT_OBSERVER
    internal Gpu.TimeoutObserver.Binding? Binding;
#endif
    internal readonly Samples Root = new();
    internal readonly Samples Viewport = new();

    internal sealed class Samples
    {
#if CHECK_ALLOCATIONS
        private readonly long[] _bytes = new long[120];
        private int _count = -10;
        private long _start;

        internal void Begin() => _start = GC.GetAllocatedBytesForCurrentThread();

        internal void End()
        {
            long delta = GC.GetAllocatedBytesForCurrentThread() - _start;
            if (_count < 0) { _count++; return; }
            if (_count < _bytes.Length)
            {
                _bytes[_count++] = delta;
                if (_count == _bytes.Length) Verify();
            }
        }

        internal void Reset() => _count = -10;

        internal void Verify()
        {
            if (_count != _bytes.Length || _bytes.AsSpan().IndexOfAnyExcept(0L) >= 0)
                throw new InvalidOperationException("Need 120 warmed zero-byte callback samples.");
        }
#else
        internal void Begin() { }
        internal void End() { }
#endif
    }
}

#if DEBUG && TIMEOUT_OBSERVER
// One private, pre-created FIFO per fresh diagnostic process. No polling, scene references or frame hooks.
internal static partial class TrialExport
{
    private static int s_started;
    private static string s_directory = "";

    internal static void Start()
    {
        if (Interlocked.Exchange(ref s_started, 1) != 0) return;
#if ANDROID
        s_directory = Android.App.Application.Context.FilesDir!.AbsolutePath;
#else
        s_directory = Path.GetTempPath();
#if !IOS
        if (!Path.GetFullPath(s_directory).StartsWith("/private/tmp/ftolive-", StringComparison.Ordinal)) return;
#endif
#endif
        new Thread(WaitForCommand) { IsBackground = true }.Start();
    }

    private static void WaitForCommand()
    {
        try
        {
            using var command = new FileStream(Path.Combine(s_directory, "ftolive-export.fifo"),
                FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1);
            if (command.ReadByte() != 'E') return;
#if ANDROID
            using var handler = new Android.OS.Handler(Android.OS.Looper.MainLooper!);
            if (!handler.Post(Export)) Console.Error.WriteLine("Trial export dispatch failed.");
#else
            Dispatch();
#endif
        }
        catch (Exception)
        {
            Console.Error.WriteLine("Trial export command failed.");
        }
    }

#if !ANDROID
    private const string SystemLibrary = "/usr/lib/libSystem.B.dylib";

    private static unsafe void Dispatch()
    {
        nint queue = System.Runtime.InteropServices.NativeLibrary.GetExport(
            System.Runtime.InteropServices.NativeLibrary.Load(SystemLibrary), "_dispatch_main_q");
        DispatchAsync(queue, 0, &OnMain);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    private static void OnMain(nint context) => Export();

    [System.Runtime.InteropServices.LibraryImport(SystemLibrary, EntryPoint = "dispatch_async_f")]
    private static unsafe partial void DispatchAsync(nint queue, nint context, delegate* unmanaged<nint, void> callback);
#endif

    private static void Export()
    {
        try
        {
            string target = Path.Combine(s_directory, "ftolive-events.json");
            using (var file = new FileStream(target + ".part", FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new System.Text.Json.Utf8JsonWriter(file))
            {
                writer.WriteStartObject();
                writer.WriteNumber("stamp", System.Diagnostics.Stopwatch.GetTimestamp());
                Begin(writer, "host", Host.TimeoutObserver.Frequency, Host.TimeoutObserver.Overflow,
                    Host.TimeoutObserver.WrongThread, Host.TimeoutObserver.Entries.Length);
                foreach (ref readonly var e in Host.TimeoutObserver.Entries)
                    Write(writer, e.Owner, e.Epoch, e.Stamp, e.Event, e.Ticket, e.Detail);
                writer.WriteEndArray();
                writer.WriteEndObject();
                Begin(writer, "gpu", Gpu.TimeoutObserver.Frequency, Gpu.TimeoutObserver.Overflow,
                    Gpu.TimeoutObserver.WrongThread, Gpu.TimeoutObserver.Entries.Length);
                foreach (ref readonly var e in Gpu.TimeoutObserver.Entries)
                    Write(writer, e.Owner, e.Epoch, e.Stamp, e.Event, e.Ticket, e.Detail);
                writer.WriteEndArray();
                writer.WriteEndObject();
                writer.WriteEndObject();
            }
            File.Move(target + ".part", target);
        }
        catch (Exception)
        {
            Console.Error.WriteLine("Trial export failed.");
        }
    }

    private static void Begin(System.Text.Json.Utf8JsonWriter writer, string name, long frequency,
        bool overflow, bool wrongThread, int count)
    {
        writer.WriteStartObject(name);
        writer.WriteNumber("frequency", frequency);
        writer.WriteBoolean("overflow", overflow);
        writer.WriteBoolean("wrongThread", wrongThread);
        writer.WriteNumber("count", count);
        writer.WriteStartArray("entries");
    }

    private static void Write(System.Text.Json.Utf8JsonWriter writer, int owner, long epoch, long stamp,
        string kind, long ticket, long detail)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(owner);
        writer.WriteNumberValue(epoch);
        writer.WriteNumberValue(stamp);
        writer.WriteStringValue(kind);
        writer.WriteNumberValue(ticket);
        writer.WriteNumberValue(detail);
        writer.WriteEndArray();
    }
}
#endif
