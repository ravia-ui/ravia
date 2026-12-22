using Ravia.Bridge;
using Ravia.Host;

namespace Ravia.Learn.Snippets;

#region CoreBridgesAndBiometrics
public sealed class VaultBridgeSnippetComponent : RaviaComponent
{
    private string _status = "Locked";

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style root = Style.Default with { Direction = FlexDirection.Column, Padding = Edges.All(16f), GapRow = 8f };
        uint rootIdx = b.OpenCol(in root, selfId.Value, 1u);
        b.SetAccessibilityRole(rootIdx, selfId.Value, 1u, AccessibilityRole.Heading);
        b.SetAccessibilityState(rootIdx, selfId.Value, 1u, AccessibilityStates.None, headingLevel: 1);
        Style textStyle = Style.Default with { FontSize = 14f };
        _ = b.Text(in textStyle, $"{_status}");
        b.CloseCol();
    }

    public async Task UnlockVaultAsync()
    {
        BiometricCapability cap = await Bridge.Biometrics.GetCapabilityAsync();
        if (cap.IsAvailable)
        {
            BiometricAuthResult auth = await Bridge.Biometrics.AuthenticateAsync(
                new BiometricAuthRequest(
                    Reason: "Unlock vault credentials",
                    Title: "Authenticate",
                    AllowDeviceCredentialFallback: true));
            if (auth.IsSucceeded)
            {
                Bridge.Preferences.SetBool("vault.unlocked", true);
                Bridge.AccessibilityAnnouncer.Announce(
                    "Vault unlocked",
                    AccessibilityAnnouncementPriority.Polite);
            }
        }

        ConnectivityState net = Bridge.Connectivity.CurrentState;
        string device = $"{Bridge.DeviceInfo.Manufacturer} {Bridge.DeviceInfo.Model} ({Bridge.DeviceInfo.Platform})";
        string app = $"{Bridge.AppInfo.Name} {Bridge.AppInfo.VersionString} ({Bridge.AppInfo.BuildString})";
        using IDisposable keepAwake = Bridge.Wakelock.AcquireScope();
        LauncherResult launched = await Bridge.Launcher.OpenAsync(new Uri("https://ravia-ui.dev/docs"));
        _status = $"{app} on {device} | net={net.Access} | open={launched.Status} | awake={Bridge.Wakelock.IsActive}";
        StateHasChanged();
    }
}
#endregion

#region PerCapabilityZeroByteTrim
public static class MinimalTrimBuilderSnippet
{
    public static RaviaAppBuilder CreateMinimalVaultBuilder() =>
        RaviaAppBuilder.Create()
            .UseTitle("Vault")
            .UseWindowConstraints(new WindowConstraints(MinWidth: 640f, MinHeight: 420f))
            .UseTitleBarStyle(WindowTitleBarStyle.InsetCustom)
            .UseFileDrop(true)
            .UseShutdownMode(WindowShutdownMode.OnLastWindowClose)
            .UseMacOsPreferences()
            .UseMacOsBiometrics()
            .UseRoot<VaultBridgeSnippetComponent>();
}
#endregion

#region MultiWindowAndCloseGuard
public static class MultiWindowSnippet
{
    public static async ValueTask<IRaviaWindow?> OpenInspectorAsync(
        IRaviaBridge bridge,
        Func<bool> hasUnsavedChanges,
        Func<CancellationToken, ValueTask<bool>> confirmDiscardAsync)
    {
        IRaviaWindow? inspector = await bridge.Windows.OpenWindowAsync(
            new WindowCreateOptions(
                Title: "Inspector",
                LogicalWidth: 420f,
                LogicalHeight: 540f,
                MinLogicalWidth: 320f,
                MinLogicalHeight: 260f,
                TitleBarStyle: WindowTitleBarStyle.InsetCustom,
                EnableFileDrop: true,
                CloseOnUnhandledEscape: false,
                CloseGuard: new DelegateWindowCloseGuard(
                    canCloseNow: () => !hasUnsavedChanges(),
                    canCloseAsync: confirmDiscardAsync)),
            contentFactory: static () => new VaultBridgeSnippetComponent());

        if (inspector is not null)
        {
            inspector.FileDropped += static evt =>
            {
                if (evt.Phase == FileDropPhase.Drop)
                {
                    _ = evt.Paths.Count;
                }
            };
        }

        return inspector;
    }
}
#endregion

#region PredictiveBackHandlerSnippet
public sealed class SheetPredictiveBackSnippetHandler : IPredictiveBackHandler
{
    private readonly Action _onChange;
    private bool _isSheetOpen = true;
    private float _backProgress;

    public SheetPredictiveBackSnippetHandler(Action onChange) => _onChange = onChange;

    public float BackProgress => _backProgress;
    public bool IsSheetOpen => _isSheetOpen;

    public bool CanHandlePredictiveBack => _isSheetOpen;

    public void OnPredictiveBackStarted(in PredictiveBackEvent e)
    {
        _backProgress = e.Progress;
        _onChange();
    }

    public void OnPredictiveBackProgressed(in PredictiveBackEvent e)
    {
        _backProgress = e.Progress;
        _onChange();
    }

    public void OnPredictiveBackCancelled()
    {
        _backProgress = 0f;
        _onChange();
    }

    public bool OnPredictiveBackCommitted()
    {
        _isSheetOpen = false;
        _backProgress = 0f;
        _onChange();
        return true;
    }
}
#endregion

#region FocusScopeAndSemanticBoxSnippet
public sealed class AccessibleToolbarSnippetComponent : RaviaComponent
{
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style col = Style.Default with { Direction = FlexDirection.Column, GapRow = 8f };
        b.OpenCol(in col, selfId.Value, 1u);

        if (!b.TryGetChild(selfId, 10u, 0u, out SemanticBox? heading, out ComponentId headingId))
        {
            heading = new SemanticBox();
            headingId = b.MountChild(selfId, 10u, 0u, heading);
        }

        heading.Role = AccessibilityRole.Heading;
        heading.HeadingLevel = 2;
        heading.AriaLabel = "Tool Palette";
        b.RenderChild(heading, headingId, paramsChanged: false);

        if (!b.TryGetChild(selfId, 20u, 0u, out FocusScope? scope, out ComponentId scopeId))
        {
            scope = new FocusScope();
            scopeId = b.MountChild(selfId, 20u, 0u, scope);
        }

        scope.Directional2D = true;
        scope.Wrap = true;
        scope.Trap = true;
        scope.AriaLabel = "Tool Grid";
        b.RenderChild(scope, scopeId, paramsChanged: false);

        b.CloseCol();
    }
}
#endregion
