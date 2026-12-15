using Ravia.Bridge;

namespace Ravia.Navigation;

public sealed partial class NavigationController
{
    /// <summary>
    /// Atomically replaces the navigation stack from a sequence of persisted route <paramref name="paths"/>
    /// without running a cold-boot entrance transition. Validates every path against <see cref="Registry"/>
    /// (<see cref="RouteRegistry.CanMatch"/>), dropping obsolete/unmatched routes gracefully.
    /// Assigns <see cref="NavTransitionKind.None"/> to root index <c>0</c> and <see cref="NavTransitionKind.Auto"/>
    /// to indices <c>1..N-1</c> while keeping <c>_outgoingEntry = null</c> and
    /// <c>_transitionDirection = NavTransitionDirection.None</c> so subsequent <see cref="Pop()"/> calls
    /// animate Back smoothly. Returns <c>false</c> without mutating the stack if zero paths match.
    /// </summary>
    public bool RestoreStack(ReadOnlySpan<string> paths)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (paths.IsEmpty)
        {
            return false;
        }

        List<NavStackEntry>? restored = null;
        for (int i = 0; i < paths.Length; i++)
        {
            string? path = paths[i];
            if (string.IsNullOrWhiteSpace(path) || !_registry.CanMatch(path))
            {
                continue;
            }

            restored ??= new List<NavStackEntry>(paths.Length);
            NavTransitionKind transition = restored.Count == 0 ? NavTransitionKind.None : NavTransitionKind.Auto;
            restored.Add(CreateEntry(path, transition, completer: null));
        }

        if (restored is null || restored.Count == 0)
        {
            return false;
        }

        FinalizeActiveTransitionNoNotify();
        for (int i = _stack.Count - 1; i >= 0; i--)
        {
            _stack[i].Completer?.TryCancel();
            CleanupEntryGuardsAndRoute(_stack[i].StableKey);
        }

        _stack.Clear();
        for (int i = 0; i < restored.Count; i++)
        {
            _stack.Add(restored[i]);
        }

        _outgoingEntry = null;
        _transitionDirection = NavTransitionDirection.None;
        _activeTransitionKind = NavTransitionKind.Auto;
        RecordMutation(NavigationMutationKind.Reset);
        _stackVersion++;
        NotifyChanged();
        return true;
    }
}

public sealed partial class ShellNavigationController
{
    /// <summary>
    /// Restores the active shell branch and per-branch navigation stacks without running entrance animations.
    /// Unmatched branches or obsolete route paths are skipped safely while preserving existing valid branch roots.
    /// Returns <c>true</c> when the active branch or at least one branch stack was restored.
    /// </summary>
    public bool RestoreState(string? activeBranchId, IReadOnlyDictionary<string, string[]> branchStacks)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(branchStacks);

        bool anyRestored = false;
        for (int i = 0; i < _branches.Length; i++)
        {
            if (branchStacks.TryGetValue(_branches[i].Id, out string[]? paths) &&
                paths is { Length: > 0 } &&
                _controllers[i].RestoreStack(paths))
            {
                anyRestored = true;
            }
        }

        int targetBranch = FindBranchIndex(activeBranchId);
        bool branchChanged = targetBranch >= 0 && targetBranch != _selectedBranchIndex;
        if (targetBranch >= 0)
        {
            _selectedBranchIndex = targetBranch;
            anyRestored = true;
        }

        if (branchChanged)
        {
            _lastBranchSelectionWasRestore = true;
            _branchSelectionVersion++;
            NotifyChanged();
        }

        return anyRestored;
    }
}

/// <summary>
/// Helpers for persisting and restoring <see cref="NavigationController"/> and
/// <see cref="ShellNavigationController"/> state via <see cref="IRestorationState"/>.
/// </summary>
public static class NavigationRestoration
{
    /// <summary>
    /// Saves the route path stack of <paramref name="controller"/> into <paramref name="writer"/>
    /// under <c>"{keyPrefix}.stack"</c>.
    /// </summary>
    public static RestorationWriteStatus Save(
        NavigationController controller,
        IRestorationWriter writer,
        string keyPrefix)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(writer);
        if (string.IsNullOrWhiteSpace(keyPrefix))
        {
            return RestorationWriteStatus.InvalidKey;
        }

        IReadOnlyList<NavStackEntry> entries = controller.Entries;
        string[] paths = new string[entries.Count];
        for (int i = 0; i < entries.Count; i++)
        {
            paths[i] = entries[i].Path;
        }

        return writer.TrySetStringList($"{keyPrefix}.stack", paths);
    }

    /// <summary>
    /// Restores the route path stack of <paramref name="controller"/> from <paramref name="reader"/>
    /// under <c>"{keyPrefix}.stack"</c>. Returns <c>true</c> if at least one valid route matched and was restored.
    /// </summary>
    public static bool TryRestore(
        NavigationController controller,
        IRestorationReader reader,
        string keyPrefix)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(reader);
        if (string.IsNullOrWhiteSpace(keyPrefix))
        {
            return false;
        }

        if (!reader.TryGetStringList($"{keyPrefix}.stack", out string[]? paths) || paths.Length == 0)
        {
            return false;
        }

        return controller.RestoreStack(paths);
    }

    /// <summary>
    /// Saves the active branch ID and every branch's route stack of <paramref name="shell"/>
    /// into <paramref name="writer"/> under <paramref name="keyPrefix"/>.
    /// </summary>
    public static RestorationWriteStatus Save(
        ShellNavigationController shell,
        IRestorationWriter writer,
        string keyPrefix)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(writer);
        if (string.IsNullOrWhiteSpace(keyPrefix))
        {
            return RestorationWriteStatus.InvalidKey;
        }

        RestorationWriteStatus status = writer.TrySetString($"{keyPrefix}.activeBranch", shell.ActiveBranch.Id);
        if (status != RestorationWriteStatus.Ok)
        {
            return status;
        }

        string[] branchIds = new string[shell.BranchCount];
        for (int i = 0; i < shell.BranchCount; i++)
        {
            ShellBranch branch = shell.GetBranch(i);
            branchIds[i] = branch.Id;
            status = Save(shell.GetBranchController(i), writer, $"{keyPrefix}.branch.{branch.Id}");
            if (status != RestorationWriteStatus.Ok)
            {
                return status;
            }
        }

        return writer.TrySetStringList($"{keyPrefix}.branches", branchIds);
    }

    /// <summary>
    /// Restores the active branch and branch navigation stacks of <paramref name="shell"/>
    /// from <paramref name="reader"/> under <paramref name="keyPrefix"/>.
    /// </summary>
    public static bool TryRestore(
        ShellNavigationController shell,
        IRestorationReader reader,
        string keyPrefix)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(reader);
        if (string.IsNullOrWhiteSpace(keyPrefix))
        {
            return false;
        }

        _ = reader.TryGetString($"{keyPrefix}.activeBranch", out string? activeBranchId);

        var branchStacks = new Dictionary<string, string[]>(shell.BranchCount, StringComparer.Ordinal);
        for (int i = 0; i < shell.BranchCount; i++)
        {
            string branchId = shell.GetBranch(i).Id;
            if (reader.TryGetStringList($"{keyPrefix}.branch.{branchId}.stack", out string[]? paths) &&
                paths.Length > 0)
            {
                branchStacks[branchId] = paths;
            }
        }

        if (activeBranchId is null && branchStacks.Count == 0)
        {
            return false;
        }

        return shell.RestoreState(activeBranchId, branchStacks);
    }
}
