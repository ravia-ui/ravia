using Ravia.Bridge;

namespace Ravia.Samples.M2b;

/// <summary>Shared state object for the <see cref="InspectorWindow"/> secondary window showcase.</summary>
public sealed class InspectorWindowState
{
    /// <summary>When <c>true</c>, closing the inspector routes through the async <see cref="IWindowCloseGuard"/>.</summary>
    public bool HasUnsavedChanges { get; set; }

    /// <summary>Pre-formatted status line displayed inside the inspector window.</summary>
    public string LastStatus { get; set; } = "InsetCustom titlebar active: drag top strip or double-click to zoom.";

    /// <summary>Pre-formatted summary of Finder files dropped onto this secondary window.</summary>
    public string DroppedSummary { get; set; } = "Drop files from Finder onto this window to inspect paths.";

    /// <summary>Simulated async close-guard confirmation.</summary>
    public ValueTask<bool> ConfirmDiscardAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(false);
        }

        // In interactive demo mode, first guarded close warns and clears dirty flag so a second close succeeds cleanly.
        if (HasUnsavedChanges)
        {
            HasUnsavedChanges = false;
            LastStatus = "Close blocked by IWindowCloseGuard (dirty flag cleared — close again to confirm).";
            return ValueTask.FromResult(false);
        }

        return ValueTask.FromResult(true);
    }
}

/// <summary>Secondary desktop window demonstrating <see cref="WindowTitleBarStyle.InsetCustom"/>, close-guard, and Finder file-drop.</summary>
public partial class InspectorWindow
{
    private readonly InspectorWindowState _state;

    /// <summary>Creates the inspector window component bound to <paramref name="state"/>.</summary>
    public InspectorWindow(InspectorWindowState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _state = state;
    }

    internal void NotifyDroppedFiles(FileDropEvent evt)
    {
        _state.DroppedSummary = evt.Phase switch
        {
            FileDropPhase.Enter => $"Finder drag entered ({evt.Paths.Count} file(s)) at ({evt.LogicalX:F0}, {evt.LogicalY:F0}).",
            FileDropPhase.Hover => $"Finder hovering ({evt.Paths.Count} file(s)) at ({evt.LogicalX:F0}, {evt.LogicalY:F0}).",
            FileDropPhase.Drop => evt.Paths.Count > 0
                ? $"Dropped {evt.Paths.Count} file(s): {evt.Paths[0]}"
                : "Dropped 0 files.",
            _ => "Finder drag left window.",
        };
        StateHasChanged();
    }

    private void ToggleDirty()
    {
        _state.HasUnsavedChanges = !_state.HasUnsavedChanges;
        _state.LastStatus = _state.HasUnsavedChanges
            ? "Close guard armed: clicking red close button blocks once."
            : "Clean state: window closes immediately with 0 B GC sync fast path.";
        StateHasChanged();
    }

    private void AllowNextClose()
    {
        _state.HasUnsavedChanges = false;
        _state.LastStatus = "Marked clean — ready to close.";
        StateHasChanged();
    }

    private void AnnounceInspector()
    {
        Bridge.AccessibilityAnnouncer.Announce(
            "Inspector window ready",
            AccessibilityAnnouncementPriority.Polite);
        _state.LastStatus = "Posted polite VoiceOver announcement from Inspector.";
        StateHasChanged();
    }
}
