using Ravia;
using Ravia.Testing;
using RaviaStarterApp;
using RaviaStarterApp.Models;
using Xunit;

namespace RaviaStarterApp.Tests;

public sealed class AppWidgetTests
{
    [Fact]
    public async Task AppShell_NavigatesToInspectorUpdatesStoreAndStaysZeroGc()
    {
        var store = new NotesStore();
        var (root, shell, overlays) = AppBootstrap.CreateShell(store);
        using var shellScope = shell;
        using var overlaysScope = overlays;
        using RaviaTestHost<AppShell> host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions
            {
                LogicalWidth = 1024f,
                LogicalHeight = 680f,
                DpiScale = 1f,
                InputModality = InputModality.Pointer,
                FocusRingMode = FocusRingMode.ExplicitOnly,
            });

        await host.WaitForSettledAsync();
        Assert.NotNull(await host.FindByKeyAsync("notes-page"));
        Assert.NotNull(await host.FindByKeyAsync("note-row-1"));

        // Zero-GC steady-state render gates (both full root dirty renders and reactive NotesStore updates).
        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "AppShellDirtyRender");
        NoteItem first = store.Items[0];
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                store.UpdateNote(first.Id, first.Title, first.Body, first.IsPinned);
                _ = host.StepFrame();
            },
            warmupIterations: 3,
            measuredIterations: 15,
            label: "NotesStoreReactiveUpdate");

        // Tap first note -> inspector opens -> save updates reactive store and returns.
        await host.TapAsync(UiTarget.ByKey("note-row-1"));
        await host.WaitForSettledAsync();
        Assert.NotNull(await host.FindByKeyAsync("inspector-page"));

        await host.TapAsync(UiTarget.ByKey("save-note-btn"));
        await host.WaitForSettledAsync();
        Assert.NotNull(await host.FindByKeyAsync("notes-page"));

        // Automated 5-rule visual & layout linter check.
        host.AssertNoVisualIssues();
    }
}
