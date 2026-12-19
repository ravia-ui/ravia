using Ravia.Controls;
using Ravia.Fx;
using Ravia.RichText;

namespace Ravia.Samples.M14.C;

/// <summary>
/// Interactive <c>M14</c> Wave 7B (<c>C7a</c>) showcase for CPU-capability controls, overlays,
/// <see cref="RichTextEditor"/>, LTR/RTL toggling, accessible static <c>Ravia.Fx</c> substitutes,
/// and <see cref="CapabilityView"/> fallbacks. Mounts strictly idle (<c>0</c> active animations,
/// <c>0 B</c> steady-state GC).
/// </summary>
public partial class LaneCShowcasePage
{
    private static readonly FxSpec s_auroraSpec = FxSpec.Aurora();
    private static readonly ColorToken s_auroraFallback = ColorToken.FromHexRgba(0x0A1224FFu);
    private static readonly FxSpec s_liquidMetalSpec = FxSpec.LiquidMetal();
    private static readonly FxSpec s_neonHeatSpec = FxSpec.NeonHeatGlow(heat: 1.3f, coolingRate: 2.5f);

    private static readonly RaviaMenuItem[] s_menuItems =
    [
        new("duplicate", "Duplicate Snapshot", RaviaIcon.Copy, "⌘D"),
        new("export", "Export Telemetry", RaviaIcon.Download, "⌘E"),
        new("sep-1", string.Empty, IsSeparator: true),
        new("delete", "Clear Cache", RaviaIcon.Trash, "⌫", IsDestructive: true),
    ];

    private static readonly ConfirmDialogOptions s_confirmOptions = new(
        Title: "Clear Software Cache?",
        Message: "This clears cached CPU raster surfaces and keeps all form input intact.",
        ConfirmLabel: "Clear Cache",
        CancelLabel: "Cancel",
        IsDestructive: true);

    private static readonly RaviaCallbackDelegate s_undoSnackbarThunk = static owner =>
        ((LaneCShowcasePage)owner).HandleSnackbarUndo();

    private static readonly RaviaCallbackDelegate<string> s_menuSelectThunk = static (owner, id) =>
        ((LaneCShowcasePage)owner).HandleMenuSelect(id);

    private readonly OverlayController _overlays = new();
    private readonly RichDocument _richDoc;
    private readonly RaviaCallback _undoSnackbarCallback;
    private readonly RaviaCallback<string> _menuSelectCallback;

    private TextDirection _direction = TextDirection.Ltr;
    private string _statusLabel = "C7a Ready";
    private string _noteText = "Software fallback note";
    private bool _checked = true;
    private bool _switchOn;
    private double _sliderValue = 65.0;
    private bool _indeterminateProgress;
    private bool _animateFx;
    private bool _shimmerActive;
    private int _neonPulseNonce;
    private bool _menuOpen;
    private int _capabilityActionCount;

    /// <summary>Initializes <see cref="LaneCShowcasePage"/> in a strictly settled rest state.</summary>
    public LaneCShowcasePage()
    {
        _undoSnackbarCallback = new RaviaCallback(this, s_undoSnackbarThunk);
        _menuSelectCallback = new RaviaCallback<string>(this, s_menuSelectThunk);
        _richDoc = CreateSampleDocument();
    }

    /// <summary>Number of times the <see cref="CapabilityView"/> fallback action button was invoked.</summary>
    public int CapabilityActionCount => _capabilityActionCount;

    /// <summary>Active text direction for the Lane C showcase subtree.</summary>
    public TextDirection ActiveDirection => _direction;

    private string DirectionLabel => _direction == TextDirection.Rtl ? "RTL" : "LTR";
    private string DirectionToggleLabel => _direction == TextDirection.Rtl ? "Switch to LTR" : "Switch to RTL";
    private string ProgressModeLabel => _indeterminateProgress ? "Indeterminate" : "Determinate";
    private string ProgressToggleLabel => _indeterminateProgress ? "Determinate Bar" : "Indeterminate Bar";
    private string FxModeLabel => _animateFx ? "Live" : "Paused";
    private string FxToggleLabel => _animateFx ? "Pause FX" : "Animate FX";

    private void ToggleDirection()
    {
        _direction = _direction == TextDirection.Ltr ? TextDirection.Rtl : TextDirection.Ltr;
        _statusLabel = _direction == TextDirection.Rtl ? "RTL Enabled" : "LTR Enabled";
        StateHasChanged();
    }

    private void ToggleIndeterminate()
    {
        _indeterminateProgress = !_indeterminateProgress;
        _statusLabel = _indeterminateProgress ? "Progress Indeterminate" : "Progress Determinate";
        StateHasChanged();
    }

    private void ToggleFxAnimation()
    {
        _animateFx = !_animateFx;
        _shimmerActive = _animateFx;
        if (_animateFx)
        {
            _neonPulseNonce++;
        }

        _statusLabel = _animateFx ? "FX Animated" : "FX Paused";
        StateHasChanged();
    }

    private void ToggleMenu()
    {
        _menuOpen = !_menuOpen;
        StateHasChanged();
    }

    private void HandleMenuSelect(string itemId)
    {
        _statusLabel = itemId switch
        {
            "duplicate" => "Menu: Duplicate",
            "export" => "Menu: Export",
            "delete" => "Menu: Clear Cache",
            _ => "Menu: Selected",
        };
        StateHasChanged();
    }

    private void OpenConfirmDialog()
    {
        RunAsync(OpenConfirmDialogAsync);
    }

    private async Task OpenConfirmDialogAsync()
    {
        bool confirmed = await _overlays.ShowConfirmAsync(s_confirmOptions);
        if (IsUnmounted)
        {
            return;
        }

        _statusLabel = confirmed ? "Dialog: Confirmed" : "Dialog: Cancelled";
        StateHasChanged();
    }

    private void ShowSnackbar()
    {
        _ = _overlays.ShowSnackbar(new SnackbarOptions(
            Message: "Software snapshot saved.",
            Severity: SnackbarSeverity.Success,
            ActionLabel: "Undo",
            OnAction: _undoSnackbarCallback));
        _statusLabel = "Toast Shown";
        StateHasChanged();
    }

    private void HandleSnackbarUndo()
    {
        _statusLabel = "Toast Undo Clicked";
        StateHasChanged();
    }

    private void HandleLightSceneAction()
    {
        _statusLabel = "LightScene Action Clicked";
        StateHasChanged();
    }

    private void HandleCapabilityFallbackAction()
    {
        _capabilityActionCount++;
        _statusLabel = "Snapshot Exported";
        StateHasChanged();
    }

    private void HandleProtectedFallbackAction()
    {
        _statusLabel = "Protected Playback Info";
        StateHasChanged();
    }

    private static RichDocument CreateSampleDocument()
    {
        var doc = new RichDocument();
        doc.InsertText("CPU-safe rich text with inline code and link.");
        int codeStart = "CPU-safe rich text with inline ".Length;
        doc.ToggleMark(RichInlineMarks.Code, new RichDocumentSelection(
            new RichDocumentPosition(0, codeStart),
            new RichDocumentPosition(0, codeStart + 4)));
        int linkStart = "CPU-safe rich text with inline code and ".Length;
        doc.SetLink("https://ravia.dev/m14", new RichDocumentSelection(
            new RichDocumentPosition(0, linkStart),
            new RichDocumentPosition(0, linkStart + 4)));
        return doc;
    }
}
