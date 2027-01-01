using Ravia.Bridge;
using Ravia.Host;
using Xunit;

namespace Ravia.Portable.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDW1MobileImeAndBridgeTests
{
    [Fact]
    public void MobileOverlayMapping_IosKeyboardAppearance_AndAndroidMultilineConfig_MatchThemeAndFieldTraits()
    {
        // iOS keyboard appearance tracks theme foreground luminance (bright foreground -> Dark keyboard; dark foreground -> Light keyboard).
        Assert.Equal(
            IosKeyboardAppearanceKind.Dark,
            MobileAutofillMapping.ResolveKeyboardAppearance(ThemePalettes.Dark.GetColor(ThemeColorId.TextPrimary)));
        Assert.Equal(
            IosKeyboardAppearanceKind.Light,
            MobileAutofillMapping.ResolveKeyboardAppearance(ThemePalettes.Light.GetColor(ThemeColorId.TextPrimary)));

        // Android multiline <TextArea>: non-single-line, TextFlagMultiLine + TextFlagCapSentences, Top|Start gravity, Enter inserts newline, NoExtractUi.
        AndroidOverlayInputConfig multiline = MobileAutofillMapping.ResolveAndroidOverlayConfig(
            AutofillContentType.None,
            isPassword: false,
            isMultiline: true,
            isImeProxy: false);
        Assert.False(multiline.IsSingleLine);
        Assert.True(multiline.UseMultilineFlag);
        Assert.True(multiline.CapSentences);
        Assert.True(multiline.TopStartGravity);
        Assert.True(multiline.AllowEnterNewline);
        Assert.True(multiline.SuppressExtractUi);
        Assert.False(multiline.SuppressAutofill);

        // Android single-line Email <TextInput>: single-line, CenterVertical|Start, Done action, autofill hint preserved.
        AndroidOverlayInputConfig email = MobileAutofillMapping.ResolveAndroidOverlayConfig(
            AutofillContentType.Email,
            isPassword: false,
            isMultiline: false,
            isImeProxy: false);
        Assert.True(email.IsSingleLine);
        Assert.False(email.UseMultilineFlag);
        Assert.False(email.TopStartGravity);
        Assert.False(email.AllowEnterNewline);
        Assert.Equal("emailAddress", email.AutofillHint);
        Assert.Equal(AndroidAutofillInputVariation.EmailAddress, email.InputVariation);

        // Password and Phone variations force single-line even if isMultiline is true.
        AndroidOverlayInputConfig password = MobileAutofillMapping.ResolveAndroidOverlayConfig(
            AutofillContentType.Password,
            isPassword: true,
            isMultiline: true);
        Assert.True(password.IsSingleLine);
        Assert.False(password.UseMultilineFlag);
        Assert.Equal(AndroidAutofillInputVariation.Password, password.InputVariation);

        AndroidOverlayInputConfig phone = MobileAutofillMapping.ResolveAndroidOverlayConfig(
            AutofillContentType.Phone,
            isPassword: false,
            isMultiline: true);
        Assert.True(phone.IsSingleLine);
        Assert.False(phone.UseMultilineFlag);

        // RichTextEditor IME proxy suppresses autofill strips while keeping multiline sentences (or single-line SubmitOnEnter).
        AndroidOverlayInputConfig richProxy = MobileAutofillMapping.ResolveAndroidOverlayConfig(
            AutofillContentType.Email,
            isPassword: false,
            isMultiline: true,
            isImeProxy: true);
        Assert.Null(richProxy.AutofillHint);
        Assert.True(richProxy.SuppressAutofill);
        Assert.True(richProxy.SuppressExtractUi);
        Assert.False(richProxy.IsSingleLine);
        Assert.True(richProxy.CapSentences);

        AndroidOverlayInputConfig chatProxy = MobileAutofillMapping.ResolveAndroidOverlayConfig(
            AutofillContentType.None,
            isPassword: false,
            isMultiline: false,
            isImeProxy: true);
        Assert.True(chatProxy.IsSingleLine);
        Assert.False(chatProxy.AllowEnterNewline);
        Assert.True(chatProxy.SuppressAutofill);
    }

    [Fact]
    public async Task AndroidNotifications_ChannelSelectionIdHashingAndApi33PermissionStateMachine_AreDeterministic()
    {
        // 1. Channel selection & deterministic non-negative FNV-1a numeric ID paired with exact string tag.
        Assert.Equal("ravia_default", MobileBridgeMapping.SelectAndroidNotificationChannelId(playSound: true));
        Assert.Equal("ravia_silent", MobileBridgeMapping.SelectAndroidNotificationChannelId(playSound: false));
        Assert.Equal("android.permission.POST_NOTIFICATIONS", MobileBridgeMapping.AndroidPostNotificationsPermission);

        int idA1 = MobileBridgeMapping.ComputeAndroidNotificationNumericId("build-done-42");
        int idA2 = MobileBridgeMapping.ComputeAndroidNotificationNumericId("build-done-42");
        int idB = MobileBridgeMapping.ComputeAndroidNotificationNumericId("build-done-43");
        Assert.True(idA1 >= 0);
        Assert.Equal(idA1, idA2);
        Assert.NotEqual(idA1, idB);
        Assert.Throws<ArgumentException>(() => MobileBridgeMapping.ComputeAndroidNotificationNumericId("   "));

        // 2. Pre-API-33 vs API 33+ POST_NOTIFICATIONS permission evaluation matrix.
        Assert.Equal(
            NotificationPermissionStatus.Granted,
            MobileBridgeMapping.EvaluateAndroidNotificationPermission(sdkInt: 31, notificationsEnabledInSettings: true, postNotificationsRuntimeGranted: false));
        Assert.Equal(
            NotificationPermissionStatus.Denied,
            MobileBridgeMapping.EvaluateAndroidNotificationPermission(sdkInt: 31, notificationsEnabledInSettings: false, postNotificationsRuntimeGranted: true));
        Assert.Equal(
            NotificationPermissionStatus.Granted,
            MobileBridgeMapping.EvaluateAndroidNotificationPermission(sdkInt: 33, notificationsEnabledInSettings: true, postNotificationsRuntimeGranted: true));
        Assert.Equal(
            NotificationPermissionStatus.Denied,
            MobileBridgeMapping.EvaluateAndroidNotificationPermission(sdkInt: 33, notificationsEnabledInSettings: false, postNotificationsRuntimeGranted: true));
        Assert.Equal(
            NotificationPermissionStatus.Denied,
            MobileBridgeMapping.EvaluateAndroidNotificationPermission(sdkInt: 33, notificationsEnabledInSettings: true, postNotificationsRuntimeGranted: false, hasActivityForPrompt: true));
        Assert.Equal(
            NotificationPermissionStatus.NotDetermined,
            MobileBridgeMapping.EvaluateAndroidNotificationPermission(sdkInt: 33, notificationsEnabledInSettings: true, postNotificationsRuntimeGranted: false, hasActivityForPrompt: false));

        // 3. Default IAndroidPlatformLifecycleSource fallback + AndroidActivityRequestCoordinator permission round-trip & cancellation.
        IAndroidPlatformLifecycleSource fallbackLifecycle = new MinimalAndroidLifecycleSource();
        AndroidRawPermissionResult fallbackResult = await fallbackLifecycle.RequestPermissionsAsync([MobileBridgeMapping.AndroidPostNotificationsPermission]);
        Assert.True(fallbackResult.IsCancelled);
        Assert.False(fallbackResult.AllGranted);

        using var reqCoordinator = new AndroidActivityRequestCoordinator();
        int observedRequestCode = -1;
        Task<AndroidRawPermissionResult> grantedTask = reqCoordinator.RequestPermissionsAsync(
            code => observedRequestCode = code,
            CancellationToken.None);
        Assert.InRange(observedRequestCode, AndroidActivityRequestCoordinator.MinRequestCode, AndroidActivityRequestCoordinator.MaxRequestCode);
        Assert.True(reqCoordinator.TryCompletePermissionResult(
            observedRequestCode,
            [MobileBridgeMapping.AndroidPostNotificationsPermission],
            [0]));
        AndroidRawPermissionResult granted = await grantedTask;
        Assert.False(granted.IsCancelled);
        Assert.True(granted.AllGranted);

        using var cts = new CancellationTokenSource();
        int cancelledCode = -1;
        Task<AndroidRawPermissionResult> cancelledTask = reqCoordinator.RequestPermissionsAsync(
            code => cancelledCode = code,
            cts.Token);
        cts.Cancel();
        AndroidRawPermissionResult cancelled = await cancelledTask;
        Assert.True(cancelled.IsCancelled);
        Assert.False(cancelled.AllGranted);
    }

    private sealed class MinimalAndroidLifecycleSource : IAndroidPlatformLifecycleSource
    {
        public object CurrentActivityObject => this;
        public object? SavedInstanceStateObject => null;
        public IDisposable RegisterResumeHandler(Action<object> onResume) => DummyDisposable.Instance;
        public IDisposable RegisterNewIntentObjectHandler(Action<object> onNewIntent) => DummyDisposable.Instance;
        public IDisposable RegisterPermissionResultObserver(Action<int, string[], int[]> onPermissionResult) => DummyDisposable.Instance;

        private sealed class DummyDisposable : IDisposable
        {
            public static readonly DummyDisposable Instance = new();
            public void Dispose() { }
        }
    }
}
