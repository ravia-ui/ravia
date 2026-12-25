using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Unicode;

namespace Ravia;

/// <summary>
/// Fault-isolation boundary catching synchronous exceptions thrown during descendant lifecycle
/// (<see cref="RaviaComponent.OnInitialized"/>, <see cref="RaviaComponent.OnParametersSet"/>) and
/// <see cref="RaviaComponent.Render"/> passes, rolling back partial <see cref="FrameArena"/> and
/// <see cref="ComponentHost"/> state in-frame and rendering <see cref="ErrorContent"/> (0 B steady-state GC).
/// </summary>
public sealed class ErrorBoundary : RaviaComponent
{
    private const uint WrapperNodeKey = 0xEB00_0001u;
    private const uint FallbackCardKey = 0xEB00_0002u;
    private const uint RetryButtonKey = 0xEB00_0003u;
    private const uint CascadingCallSiteId = 0xEB00_0010u;
    private const ushort RetryButtonSlotId = 1;
    private const int CachedMessageCapacity = 256;

    [InlineArray(CachedMessageCapacity)]
    private struct MessageUtf8Buffer
    {
        private byte _element0;
    }

    private Exception? _currentException;
    private int _consecutiveErrorCount;
    private int _cachedMessageLen;
    private int _lastRecoverKey;
    private bool _hasRecoverKeyBaseline;
    private bool _inRenderCatch;
    private MessageUtf8Buffer _cachedMessageUtf8;

    /// <summary>Protected child subtree rendered while <see cref="CurrentException"/> is <c>null</c>.</summary>
    [Parameter]
    public RenderFragment ChildContent { get; set; }

    /// <summary>
    /// Optional custom fallback template rendered when an exception is caught. When unset, an accessible,
    /// touch-compliant default error card with a <c>"Retry"</c> button is rendered.
    /// </summary>
    [Parameter]
    public RenderFragment<Exception> ErrorContent { get; set; }

    /// <summary>Optional callback invoked once each time a new exception is caught by this boundary.</summary>
    [Parameter]
    public RaviaCallback<Exception> OnError { get; set; }

    /// <summary>Optional style override applied to the boundary's outer wrapper container.</summary>
    [Parameter]
    public StyleOverride Style { get; set; }

    /// <summary>
    /// Maximum number of consecutive faults handled before rethrowing (prevents infinite synchronous
    /// <c>OnError -&gt; Recover()</c> loops; defaults to <c>100</c>).
    /// </summary>
    [Parameter]
    public int MaximumErrorCount { get; set; } = 100;

    /// <summary>
    /// Optional declarative recovery token for <c>.ravia</c> templates without <c>@ref</c>: incrementing
    /// <see cref="RecoverKey"/> while faulted automatically invokes <see cref="Recover"/> during <see cref="OnParametersSet"/>.
    /// </summary>
    [Parameter]
    public int RecoverKey { get; set; }

    /// <summary>Exception currently held by this boundary, or <c>null</c> when healthy.</summary>
    public Exception? CurrentException => _currentException;

    /// <summary>True while this boundary is displaying fallback content for a caught exception.</summary>
    public bool HasError => _currentException is not null;

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (!_hasRecoverKeyBaseline)
        {
            _hasRecoverKeyBaseline = true;
            _lastRecoverKey = RecoverKey;
            return;
        }

        if (RecoverKey != _lastRecoverKey)
        {
            _lastRecoverKey = RecoverKey;
            if (_currentException is not null)
            {
                Recover();
            }
        }
    }

    /// <summary>
    /// Clears <see cref="CurrentException"/> and marks this boundary dirty so <see cref="ChildContent"/>
    /// re-mounts on the next demand-driven render pass (0 B GC).
    /// </summary>
    public void Recover()
    {
        if (_currentException is null)
        {
            return;
        }

        _currentException = null;
        _cachedMessageLen = 0;
        if (!_inRenderCatch)
        {
            StateHasChanged();
        }
    }

    /// <summary>
    /// Transitions this boundary into its faulted state for <paramref name="exception"/> (e.g., forwarded
    /// from an asynchronous handler via <c>[CascadingParameter] ErrorBoundary</c>).
    /// </summary>
    public void HandleException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        int maxErrors = Math.Max(0, MaximumErrorCount);
        _consecutiveErrorCount++;
        if (_consecutiveErrorCount > maxErrors)
        {
            ExceptionDispatchInfo.Capture(exception).Throw();
        }

        _currentException = exception;
        CacheExceptionMessageUtf8(exception);
        if (OwningHost is ComponentHost concreteHost)
        {
            concreteHost.NotifyUnhandledComponentException(exception, "ErrorBoundary");
        }

        if (OnError.HasValue)
        {
            OnError.Invoke(exception);
        }

        StateHasChanged();
    }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style wrapperStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            AlignItems = AlignItems.Stretch,
            MinWidth = Dimension.Px(0f),
        };
        if (Style.HasAny)
        {
            Style.ApplyTo(ref wrapperStyle);
            if (Style.HasVisualEffect)
            {
                VisualEffect fx = VisualEffect.Identity;
                Style.ApplyVisualEffectTo(ref fx);
                if (!fx.IsIdentity)
                {
                    b.AttachVisualEffect(ref wrapperStyle, in fx);
                }
            }
        }

        ErrorBoundary self = this;
        using CascadingValueScope<ErrorBoundary> scope = b.PushCascadingValue(
            selfId,
            CascadingCallSiteId,
            WrapperNodeKey,
            in self,
            name: null,
            isFixed: true);

        uint wrapperNodeIdx = b.OpenBox(in wrapperStyle, selfId.Value, WrapperNodeKey);
        if (Style.HasAny)
        {
            StyleOverride styleOverride = Style;
            if (styleOverride.HasEffects)
            {
                b.ApplyStyleOverrideEffects(wrapperNodeIdx, in styleOverride);
            }

            if (styleOverride.HasFxPatch)
            {
                b.ApplyStyleOverrideFx(wrapperNodeIdx, in styleOverride);
            }

            b.ApplyStyleOverrideLayout(wrapperNodeIdx, in styleOverride);
        }

        int maxErrors = Math.Max(0, MaximumErrorCount);
        while (true)
        {
            if (_currentException is { } activeEx)
            {
                RenderFaultedContent(ref b, selfId, activeEx);
                break;
            }

            if (!ChildContent.HasValue)
            {
                _consecutiveErrorCount = 0;
                break;
            }

            ComponentHost? concreteHost = b.ComponentHost as ComponentHost;
            FrameArena? arena = b.Arena;
            FrameBuilderState savedBuilder = b._state;
            StyleScopeCheckpoint styleScopeCp = b._state.CaptureStyleScopeCheckpoint();
            ArenaOverlayCheckpoint arenaCp = arena is not null
                ? ComponentHost.CaptureArenaCheckpoint(arena)
                : default;
            ComponentHost.ErrorBoundaryTryScope hostScope = concreteHost is not null
                ? concreteHost.BeginErrorBoundaryTry(b.NodeCount)
                : default;

            try
            {
                ChildContent.Invoke(ref b);
                concreteHost?.CommitErrorBoundaryTry(in hostScope);
                _consecutiveErrorCount = 0;
                break;
            }
            catch (Exception ex)
            {
                b._state = savedBuilder;
                b._state.RestoreStyleScopeCheckpointForce(in styleScopeCp);
                if (concreteHost is not null)
                {
                    concreteHost.RollbackErrorBoundaryTry(in hostScope, arena, in arenaCp);
                }
                else if (arena is not null && !arena.IsDisposed)
                {
                    ComponentHost.RepairAndRestoreArenaCheckpoint(arena, in arenaCp);
                }

                _consecutiveErrorCount++;
                if (_consecutiveErrorCount > maxErrors)
                {
                    throw;
                }

                Exception caught = ex;
                _currentException = caught;
                CacheExceptionMessageUtf8(caught);
                concreteHost?.NotifyUnhandledComponentException(caught, "ErrorBoundary");
                if (OnError.HasValue)
                {
                    bool prevInCatch = _inRenderCatch;
                    _inRenderCatch = true;
                    try
                    {
                        OnError.Invoke(caught);
                    }
                    finally
                    {
                        _inRenderCatch = prevInCatch;
                    }
                }

                // If OnError called Recover() synchronously (_currentException == null), retry immediately
                // up to MaximumErrorCount without passing null to ErrorContent.
                if (_currentException is not { } activeFault)
                {
                    continue;
                }

                RenderFaultedContent(ref b, selfId, activeFault);
                break;
            }
        }

        b.CloseBox();
    }

    /// <inheritdoc />
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == RetryButtonSlotId && e.Kind == UiEventKind.Click)
        {
            Recover();
        }
    }

    private void RenderFaultedContent(scoped ref FrameBuilder b, ComponentId selfId, Exception exception)
    {
        if (ErrorContent.HasValue)
        {
            ErrorContent.Invoke(ref b, in exception);
            return;
        }

        bool isTouch = b.Arena is { InputModality: InputModality.Touch };
        float btnMinSize = isTouch ? 44f : 36f;

        Style cardStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            FlexWrap = FlexWrap.Wrap,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            MinWidth = Dimension.Px(0f),
            Padding = new Edges(12f, 14f, 12f, 14f),
            GapRow = 8f,
            GapColumn = 12f,
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.Danger),
            BorderRadius = Corners.All(10f),
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
        };
        uint cardNode = b.OpenBox(in cardStyle, selfId.Value, FallbackCardKey);
        b.SetAccessibilityLabel(cardNode, selfId.Value, FallbackCardKey, "Component error");

        Style textCol = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Column,
            FlexGrow = 1f,
            FlexShrink = 1f,
            MinWidth = Dimension.Px(140f),
            GapRow = 2f,
        };
        _ = b.OpenBox(in textCol);

        Style titleStyle = global::Ravia.Style.Default with
        {
            FontSize = 13f,
            FontWeight = 700,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
        _ = b.Text(in titleStyle, "Something went wrong"u8);

        ReadOnlySpan<byte> msgUtf8 = _cachedMessageLen > 0
            ? ((ReadOnlySpan<byte>)_cachedMessageUtf8)[.._cachedMessageLen]
            : "An unexpected component error occurred."u8;
        Style msgStyle = global::Ravia.Style.Default with
        {
            FontSize = 12f,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary),
        };
        _ = b.Text(in msgStyle, msgUtf8);

        b.CloseBox();

        Style retryBtnStyle = global::Ravia.Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.Center,
            MinWidth = Dimension.Px(MathF.Max(btnMinSize, 68f)),
            MinHeight = Dimension.Px(btnMinSize),
            Padding = new Edges(8f, 14f, 8f, 14f),
            BorderRadius = Corners.All(8f),
            Background = ColorToken.FromRgba(29, 78, 216, 255),
            Flags = StyleFlags.RoleButton,
        };
        _ = b.OpenBox(
            in retryBtnStyle,
            selfId.Value,
            RetryButtonKey,
            InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.Ripple,
            RetryButtonSlotId);
        Style retryLabelStyle = global::Ravia.Style.Default with
        {
            FontSize = 12f,
            FontWeight = 600,
            TextColor = ColorToken.FromRgba(255, 255, 255, 255),
        };
        _ = b.Text(in retryLabelStyle, "Retry"u8);
        b.CloseBox();

        b.CloseBox();
    }

    private void CacheExceptionMessageUtf8(Exception exception)
    {
        string? msg;
        try
        {
            msg = exception.Message;
        }
        catch
        {
            msg = null;
        }

        if (string.IsNullOrEmpty(msg))
        {
            _cachedMessageLen = 0;
            return;
        }

        Span<byte> dest = _cachedMessageUtf8;
        OperationStatus status = Utf8.FromUtf16(
            msg.AsSpan(),
            dest,
            out int charsRead,
            out int bytesWritten,
            replaceInvalidSequences: true,
            isFinalBlock: false);
        if (status == OperationStatus.DestinationTooSmall && charsRead < msg.Length && bytesWritten > 0)
        {
            int prevClusterStart = Utf8TextSegmentation.FindPrevGraphemeBoundary(dest[..bytesWritten], bytesWritten);
            int tailChars = Encoding.UTF8.GetCharCount(dest[prevClusterStart..bytesWritten]);
            int tailStartChar = Math.Max(0, charsRead - tailChars);
            int fullElemLen = StringInfo.GetNextTextElementLength(msg.AsSpan(tailStartChar));
            if (tailStartChar + fullElemLen > charsRead)
            {
                bytesWritten = prevClusterStart;
            }
        }

        _cachedMessageLen = bytesWritten;
    }
}
