---
title: In-App Purchases & Push Notifications
description: Add Apple StoreKit 2 and Google Play Billing v7 subscriptions/purchases alongside APNs and Firebase Cloud Messaging remote push notifications with NativeAOT safety and zero trim overhead when unused.
---

`Ravia.Billing` and `Ravia.PushNotifications` provide opt-in commercial store capabilities for Apple (iOS 16+ / macOS 13+) and Android (API 28+) apps with `0 B` trim overhead when unreferenced, `IsAotCompatible=true`, zero reflection, zero `Microsoft.Maui.Controls`, and deterministic `InMemory*` test doubles for desktop and CI.

| Package | Platforms | What it contains |
|---|---|---|
| `Ravia.Billing` | all | `IBillingService` contract, `BillingRequestValidator`, `BillingEntitlementIndex`, `BillingWireCodec`, `InMemoryBillingService`, `UnsupportedBillingService` |
| `Ravia.Billing.Apple` | iOS 16+, macOS 13+ | Swift `@_cdecl` `RaviaBillingApple.xcframework` wrapping official Apple **StoreKit 2** |
| `Ravia.Billing.Android` | Android 9+ (API 28) | Bare-Activity Kotlin `.aar` over pure-callback `com.android.billingclient:billing:7.1.1` (zero `kotlinx.coroutines`, zero AndroidX UI) |
| `Ravia.PushNotifications` | all | `IPushNotificationService` contract, `PushTopicValidator`, `PushTokenFormatter`, `PushPayloadParser`, `PushLaunchTapBuffer`, `InMemoryPushNotificationService` |
| `Ravia.PushNotifications.Apple` | iOS 16+, macOS 13+ | Swift `@_cdecl` `RaviaPushNotificationsApple.xcframework` wrapping `UNUserNotificationCenter` + APNs remote registration over `AppleHostHooksCoordinator` |
| `Ravia.PushNotifications.Android` | Android 9+ (API 28) | Bare-Activity Kotlin `.aar` over `com.google.firebase:firebase-messaging:24.1.0` with opt-in `RaviaFirebaseMessagingService` and `IAndroidHostHooks` wiring |

---

## Registering platform adapters

Register the platform adapters in your mobile/desktop host `BridgeFactory` (or via `RaviaAppBuilder`):

```csharp
// iOS AppDelegate.BridgeFactory / macOS ComposeBridge
services.RegisterAppleBilling(hostContext);
services.RegisterApplePushNotifications(hostContext);

// Android MainActivity.BridgeFactory
services.RegisterAndroidBilling(hostContext);
services.RegisterAndroidPushNotifications(hostContext);
```

Apps using `RaviaAppBuilder` can call `builder.UseAppleBilling().UseApplePushNotifications()` on Apple or `builder.UseAndroidBilling().UseAndroidPushNotifications()` on Android. Registration is lazy: native `.xcframework` / `.aar` handles are created on first use.

---

## In-app purchases & subscriptions (`Ravia.Billing`)

[!code-csharp[LaneDW3bSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3bSnippets.cs#BillingPurchaseAndFinish)]

### StoreKit 2 & Google Play Billing v7 rules to respect

1. **Always pass explicit `BillingProductKind`:** Google Play Billing v7 partitions `INAPP` (consumables & non-consumables) and `SUBS` (subscriptions). Subscription purchases on Play require `OfferToken` from `BillingProduct.SubscriptionOffers`.
2. **Never auto-finish `Pending` transactions:** Ask-to-Buy (Apple) and pending cash/carrier payments (Play) return `BillingStatus.Pending` with `BillingTransactionState.Pending`. `FinishTransactionAsync` rejects `Pending` transactions with `BillingStatus.InvalidState`. Wait for `TransactionUpdated` with `BillingTransactionState.Purchased`, verify `VerificationPayload` (StoreKit 2 JWS) or `PurchaseToken` (Play) on your backend, and then call `FinishTransactionAsync` within 3 days so Google Play does not auto-refund.
3. **Drain unfinished transactions & handle revocations on startup:** Never call `RestorePurchasesAsync` automatically on launch (on Apple it calls `AppStore.sync()`, which can prompt for Apple ID credentials). Instead, drain `GetUnfinishedTransactionsAsync()` and hydrate `BillingEntitlementIndex`:

[!code-csharp[LaneDW3bSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3bSnippets.cs#BillingColdStartAndRevocation)]

### Android consumer runtime closure for Google Play Billing

`Ravia.Billing.Android`'s Kotlin `.aar` compiles with `compileOnly("com.android.billingclient:billing:7.1.1")` so apps that do not ship Play Billing yet (or debug builds) dex and R8-shrink cleanly without pulling Play Billing into the APK. When enabling live Google Play Billing in your Android app `.csproj`, add the official `.NET for Android` NuGet package:

```xml
<ItemGroup>
  <PackageReference Include="Xamarin.Android.Google.BillingClient" Version="7.1.1.*" />
  <!-- If your app does not already reference Ravia.Bridge.MauiEssentials: -->
  <PackageReference Include="Xamarin.Kotlin.StdLib" Version="2.1.0.*" />
</ItemGroup>
```

---

## Remote push notifications (`Ravia.PushNotifications`)

[!code-csharp[LaneDW3bSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3bSnippets.cs#PushRegistrationAndColdStartTap)]

### Apple APNs behavior & local `INotifications` coexistence

- **Unbundled macOS CLI safety:** `RaviaPushNotificationsApple` checks `Bundle.main.bundleIdentifier != nil` before touching `UNUserNotificationCenter.current()`. Unbundled CLI tools receive `PushStatus.RequiresAppBundle` instead of aborting.
- **Local `INotifications` coexistence:** The Swift `UNUserNotificationCenterDelegate` weak-chains any existing delegate and filters exclusively on `trigger is UNPushNotificationTrigger`, so local notifications scheduled via `Ravia.Bridge.INotifications` keep presenting and routing cleanly.
- **Topics & registration timeout:** `Capabilities.SupportsTopics` is `false` on Apple APNs (`SubscribeToTopicAsync` returns `PushStatus.Unsupported`). `ApplePushOptions.RegistrationTimeout` defaults to `20 s` (clamped `1 s..120 s`), returning `PushStatus.TimedOut` on simulators or offline devices.
- **Cold-start scene taps:** `IosRaviaAppDelegate` captures `UISceneConnectionOptions.NotificationResponse` (and `LaunchOptionsRemoteNotificationKey`) into `AppleHostHooksCoordinator`; call `TakePendingLaunchNotification()` during `OnInitialized()` to consume any cold-start tap without re-entrancy on `NotificationTapped +=`.

### Android FCM consumer runtime wiring

`Ravia.PushNotifications.Android`'s Kotlin `.aar` compiles with `compileOnly("com.google.firebase:firebase-messaging:24.1.0")` and disables `RaviaFirebaseMessagingService` by default via `@bool/ravia_fcm_service_enabled` (`false`) so apps without Firebase still build and run cleanly under Release R8 (returning `PushStatus.NotConfigured`).

To enable live Firebase Cloud Messaging in your Android app:

1. Add the official `.NET for Android` Firebase Messaging NuGet package and your `google-services.json`:
   ```xml
   <ItemGroup>
     <PackageReference Include="Xamarin.Firebase.Messaging" Version="124.1.0.*" />
     <GoogleServicesJson Include="google-services.json" />
   </ItemGroup>
   ```
2. Override the manifest service gate in `Resources/values/bools.xml`:
   ```xml
   <resources>
     <bool name="ravia_fcm_service_enabled">true</bool>
   </resources>
   ```
3. On Android 13+ (API 33), `RegisterAsync` requests `POST_NOTIFICATIONS` via `IAndroidHostHooks.RequestPermissionsAsync`. On Android 9–12L (API 28–32), it checks `NotificationManager.AreNotificationsEnabled()`.

---

## Testing & native auto-build switches

Use `InMemoryBillingService` and `InMemoryPushNotificationService` in unit tests and desktop simulators without live App Store Connect or Firebase credentials:

[!code-csharp[LaneDW3bSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW3bSnippets.cs#InMemoryBillingAndPushTesting)]

In-repo builds automatically compile missing or stale Swift `.xcframework` and Kotlin `.aar` binaries via `tools/Ravia.AppleNativeBuild.targets` and `tools/Ravia.AndroidNativeBuild.targets`:

- Opt out of Apple Swift rebuilds with `-p:RaviaSkipAppleNativeBuild=true`.
- Opt out of Android Kotlin `.aar` rebuilds with `-p:RaviaSkipAndroidNativeBuild=true`.
- Interactive desktop showcase tabs are available via `dotnet run --project samples/Ravia.Samples.M8c2a -- --tab=billing` and `--tab=push`.
