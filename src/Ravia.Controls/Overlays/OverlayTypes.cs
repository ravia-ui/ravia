namespace Ravia.Controls;

/// <summary>
/// Non-boxing outcome returned when awaiting <see cref="IOverlayService.ShowDialogAsync{TResult}"/>
/// or <see cref="IOverlayService.ShowSheetAsync{TResult}"/>.
/// </summary>
/// <typeparam name="T">Payload type resolved by the modal.</typeparam>
public readonly struct OverlayResult<T>
{
    /// <summary>Cancelled/dismissed outcome with <see cref="IsConfirmed"/> set to <c>false</c>.</summary>
    public static OverlayResult<T> Cancelled => default;

    /// <summary>True when closed via <see cref="ModalContext{TResult}.Close"/>; false when dismissed or cancelled.</summary>
    public readonly bool IsConfirmed;

    /// <summary>Value passed to <see cref="ModalContext{TResult}.Close"/> when confirmed.</summary>
    public readonly T? Value;

    /// <summary>Creates an <see cref="OverlayResult{T}"/>.</summary>
    public OverlayResult(bool isConfirmed, T? value)
    {
        IsConfirmed = isConfirmed;
        Value = value;
    }

    /// <summary>Creates a confirmed outcome carrying <paramref name="value"/>.</summary>
    public static OverlayResult<T> Confirmed(T value) => new(true, value);
}

/// <summary>Presentation mode for <see cref="IOverlayService.ShowSheetAsync{TResult}"/>.</summary>
public enum SheetPresentationMode : byte
{
    /// <summary>Draggable spring-coupled bottom sheet on <see cref="WindowSizeClass.Compact"/>; centered dialog on <see cref="WindowSizeClass.Medium"/>/<see cref="WindowSizeClass.Expanded"/>.</summary>
    Adaptive = 0,

    /// <summary>Always presents as a bottom-docked draggable sheet regardless of viewport width.</summary>
    AlwaysSheet = 1,

    /// <summary>Always presents as a centered modal dialog regardless of viewport width.</summary>
    AlwaysDialog = 2,
}

/// <summary>Semantic severity level for <see cref="SnackbarOptions"/>.</summary>
public enum SnackbarSeverity : byte
{
    /// <summary>Neutral informational toast.</summary>
    Info = 0,

    /// <summary>Positive completion toast.</summary>
    Success = 1,

    /// <summary>Cautionary warning toast.</summary>
    Warning = 2,

    /// <summary>Error / failure toast.</summary>
    Error = 3,
}

/// <summary>Configuration for <see cref="IOverlayService.ShowDialogAsync{TResult}"/>.</summary>
/// <param name="Title">Optional modal header title.</param>
/// <param name="MaxWidth">Maximum dialog card width in logical points (default <c>480 pt</c>).</param>
/// <param name="Dismissible">When <c>true</c> (default), backdrop click, <c>Escape</c>, and Back dismiss the dialog.</param>
/// <param name="ShowCloseButton">When <c>true</c> (default) and <paramref name="Dismissible"/> is <c>true</c>, renders a top-right close button when <paramref name="Title"/> is set.</param>
public readonly record struct DialogOptions(
    string? Title = null,
    float MaxWidth = 480f,
    bool Dismissible = true,
    bool ShowCloseButton = true);

/// <summary>Configuration for <see cref="IOverlayService.ShowSheetAsync{TResult}"/>.</summary>
/// <param name="Title">Optional sheet header title.</param>
/// <param name="MaxDialogWidth">Maximum dialog width when presented as a centered dialog on Medium/Expanded viewports (default <c>520 pt</c>).</param>
/// <param name="CompactHeightFraction">Target viewport height fraction when presented as a compact bottom sheet (default <c>0.65</c>).</param>
/// <param name="Dismissible">When <c>true</c> (default), backdrop click, downward drag past threshold, <c>Escape</c>, and Back dismiss the sheet.</param>
/// <param name="ShowDragHandle">When <c>true</c> (default), renders a top grab handle on compact bottom sheets.</param>
/// <param name="Presentation">Adaptive vs. forced sheet/dialog presentation mode.</param>
public readonly record struct SheetOptions(
    string? Title = null,
    float MaxDialogWidth = 520f,
    float CompactHeightFraction = 0.65f,
    bool Dismissible = true,
    bool ShowDragHandle = true,
    SheetPresentationMode Presentation = SheetPresentationMode.Adaptive);

/// <summary>Configuration for <see cref="IOverlayService.ShowConfirmAsync"/> and <see cref="ConfirmDialog"/>.</summary>
/// <param name="Title">Dialog title.</param>
/// <param name="Message">Body message explaining the action.</param>
/// <param name="ConfirmLabel">Affirmative action button label (default <c>"Confirm"</c>).</param>
/// <param name="CancelLabel">Cancel action button label (default <c>"Cancel"</c>).</param>
/// <param name="IsDestructive">When <c>true</c>, styles the confirm button with <see cref="ThemeColorId.Danger"/> and places Cancel first in focus order.</param>
/// <param name="Dismissible">When <c>true</c> (default), backdrop click, <c>Escape</c>, and Back cancel the dialog.</param>
public readonly record struct ConfirmDialogOptions(
    string Title,
    string Message,
    string ConfirmLabel = "Confirm",
    string CancelLabel = "Cancel",
    bool IsDestructive = false,
    bool Dismissible = true);

/// <summary>Configuration for <see cref="IOverlayService.ShowSnackbar"/>.</summary>
/// <param name="Message">Primary toast message text.</param>
/// <param name="ActionLabel">Optional action button label.</param>
/// <param name="OnAction">Optional zero-GC callback invoked when the action button is clicked.</param>
/// <param name="Severity">Visual severity accent and icon.</param>
/// <param name="Duration">Auto-dismiss duration (defaults to <c>3.5 s</c>; pass <see cref="TimeSpan.Zero"/> for manual dismiss only).</param>
public readonly record struct SnackbarOptions(
    string Message,
    string? ActionLabel = null,
    RaviaCallback OnAction = default,
    SnackbarSeverity Severity = SnackbarSeverity.Info,
    TimeSpan? Duration = null);
