#if !DEBUG
#error Diagnostic data cannot be compiled into Release.
#endif
using System.Diagnostics;

#if OBSERVE_GPU
namespace Ravia.Gpu;
#else
namespace Ravia.Host;
#endif

// Only linked in the two disposable diagnostic assemblies. No owner references in the trace.
internal static class TimeoutObserver
{
    internal readonly record struct Entry(int Owner, long Epoch, long Stamp, string Event, long Ticket, long Detail);
    private static readonly Entry[] Buffer = new Entry[4096];
    private static int s_count, s_owners;
    private static readonly int UiThread = Environment.CurrentManagedThreadId;
    internal static bool WrongThread { get; private set; }
    internal static bool Overflow { get; private set; }
    internal static long Frequency => Stopwatch.Frequency;
    internal static ReadOnlySpan<Entry> Entries => Buffer.AsSpan(0, s_count);

    internal static int Register()
    {
        int id = ++s_owners;
        Write(id, 0, "registered");
        return id;
    }

    internal static void Write(int owner, long epoch, string kind, long ticket = 0, long detail = 0)
    {
        if (UiThread != Environment.CurrentManagedThreadId) { WrongThread = true; return; }
        if (s_count == Buffer.Length) { Overflow = true; return; }
        Buffer[s_count++] = new(owner, epoch, Stopwatch.GetTimestamp(), kind, ticket, detail);
    }

#if OBSERVE_GPU
    [ThreadStatic]
    internal static Binding? Active;

    // One binding per recovery pump. No surface or controller retained by the static trace.
    internal sealed class Binding(int pump)
    {
        internal long Epoch { get; private set; }
        internal int Pump => pump;
        internal int Surface;
        internal bool Presented, Requested, Spent;

        internal void Cancel()
        {
            Write(Surface, Epoch, "unbind", pump);
            Epoch++;
            Surface = 0;
            Presented = Requested = false;
        }

        internal void Request(bool cached)
        {
            if (Surface != Scenario.Owner || !Presented || Requested || Spent ||
                Scenario.Initial || Scenario.Cached != cached) return;
            Requested = true;
            Write(Surface, Epoch, "arm-request", pump);
        }
    }

    internal static void Before(RaviaGpuSurface surface, bool cached)
    {
        if (Active is not { } binding) { Write(surface.TraceId, 0, "unbound"); return; }
        int owner = surface.TraceId;
        if (surface.TracePump != binding.Pump || surface.TraceEpoch != binding.Epoch)
        {
            surface.InjectCachedTimeouts = surface.InjectFullTimeouts = 0;
            surface.TracePump = binding.Pump;
            surface.TraceEpoch = binding.Epoch;
        }
        if (binding.Surface != owner)
        {
            binding.Presented = binding.Requested = false;
            binding.Surface = owner;
            binding.Spent = surface.TraceArmed;
            Write(owner, binding.Epoch, "bind", binding.Pump);
        }
        if (owner == Scenario.Owner && !surface.TraceArmed && (Scenario.Initial || binding.Requested))
        {
            binding.Spent = surface.TraceArmed = true;
            binding.Requested = false;
            if (cached != Scenario.Cached)
                Write(owner, binding.Epoch, "intervening-attempt", binding.Pump);
            else
            {
                surface.InjectCachedTimeouts = cached ? Scenario.Count : 0;
                surface.InjectFullTimeouts = cached ? 0 : Scenario.Count;
                Write(owner, binding.Epoch, "armed", binding.Pump, Scenario.Count);
            }
        }
        Write(owner, binding.Epoch, cached ? "cached-attempt" : "full-attempt", binding.Pump);
    }

    internal static void Result(int owner, RaviaStatus result)
    {
        if (Active is not { } binding) return;
        if (owner == binding.Surface && result == RaviaStatus.Ok) binding.Presented = true;
        Write(owner, binding.Epoch, "native-result", binding.Pump, (int)result);
    }
#endif
}
