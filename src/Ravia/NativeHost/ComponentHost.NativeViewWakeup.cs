namespace Ravia;

public sealed partial class ComponentHost
{
    /// <summary>
    /// Marks <paramref name="id"/> dirty and invokes the registered host wakeup callback even when called
    /// on the OS UI thread (e.g., from native AppKit/UIKit/Android widget callbacks executing outside
    /// Ravia's input dispatch), ensuring demand-driven frame wakeups across macOS, iOS, Android,
    /// Add-to-App <c>RaviaView</c>, and Web at 0 B steady-state GC and 0.0% idle CPU.
    /// </summary>
    internal void NotifyExternalDirtyAndWakeup(ComponentId id)
    {
        if (!id.IsValid)
        {
            return;
        }

        if (Environment.CurrentManagedThreadId != Volatile.Read(ref _uiThreadId))
        {
            MarkComponentDirty(id);
            return;
        }

        MarkComponentDirtyOnUiThread(id);

        Action? wakeup;
        lock (_pendingLock)
        {
            wakeup = _crossThreadWakeup;
        }

        wakeup?.Invoke();
    }
}
