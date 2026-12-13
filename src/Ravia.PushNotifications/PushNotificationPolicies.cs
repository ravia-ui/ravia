using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ravia.PushNotifications;

/// <summary>Validates Firebase Cloud Messaging topic names (<c>^[a-zA-Z0-9\-_.~%]{1,900}$</c>).</summary>
public static partial class PushTopicValidator
{
    /// <summary>Maximum allowed FCM topic length.</summary>
    public const int MaxTopicLength = 900;

    /// <summary>Returns <c>true</c> if <paramref name="topic"/> matches the valid topic grammar.</summary>
    public static bool IsValid(string? topic) =>
        !string.IsNullOrEmpty(topic) &&
        topic.Length <= MaxTopicLength &&
        TopicRegex().IsMatch(topic);

    /// <summary>Validates <paramref name="topic"/> and outputs a diagnostic message on failure.</summary>
    public static bool TryValidate(string? topic, out string? errorMessage)
    {
        if (string.IsNullOrEmpty(topic))
        {
            errorMessage = "Topic name cannot be empty.";
            return false;
        }

        if (topic.Length > MaxTopicLength)
        {
            errorMessage = $"Topic name exceeds the {MaxTopicLength}-character limit.";
            return false;
        }

        if (!TopicRegex().IsMatch(topic))
        {
            errorMessage = "Topic name may only contain ASCII letters, digits, '-', '_', '.', '~', and '%'.";
            return false;
        }

        errorMessage = null;
        return true;
    }

    [GeneratedRegex("^[a-zA-Z0-9\\-_.~%]{1,900}$", RegexOptions.CultureInvariant)]
    private static partial Regex TopicRegex();
}

/// <summary>Lowercase hex encoding and safe redaction for APNs/FCM push tokens.</summary>
public static class PushTokenFormatter
{
    private const string HexChars = "0123456789abcdef";

    /// <summary>Encodes raw APNs binary token bytes to a lowercase hexadecimal string.</summary>
    public static string ToLowerHex(ReadOnlySpan<byte> deviceToken)
    {
        if (deviceToken.IsEmpty)
        {
            return string.Empty;
        }

        return string.Create(deviceToken.Length * 2, deviceToken.ToArray(), static (chars, bytes) =>
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                byte b = bytes[i];
                chars[i * 2] = HexChars[b >> 4];
                chars[(i * 2) + 1] = HexChars[b & 0x0F];
            }
        });
    }

    /// <summary>Returns a redacted display form of <paramref name="token"/> safe for UI labels and logs.</summary>
    public static string FormatRedactedToken(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return "(none)";
        }

        if (token.Length <= 10)
        {
            return "****";
        }

        return string.Concat(token.AsSpan(0, 6), "…", token.AsSpan(token.Length - 4));
    }
}

/// <summary>
/// Zero-reflection, <c>using JsonDocument</c>-based parser for APNs and FCM remote push payloads.
/// Enforces a strict <see cref="MaxPayloadBytes"/> (<c>64 KiB</c>) cap and never leaks pooled JSON buffers.
/// </summary>
public static class PushPayloadParser
{
    /// <summary>Maximum permitted UTF-8 push payload size (<c>64 KiB</c>).</summary>
    public const int MaxPayloadBytes = 64 * 1024;

    private static readonly IReadOnlyDictionary<string, string> s_emptyData =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(0, StringComparer.Ordinal));

    /// <summary>Parses a UTF-8 JSON APNs or FCM push payload into a <see cref="PushNotificationMessage"/>.</summary>
    public static bool TryParse(
        ReadOnlySpan<byte> utf8Json,
        out PushNotificationMessage message,
        out string? errorMessage,
        DateTimeOffset? receivedAtUtc = null)
    {
        if (utf8Json.IsEmpty)
        {
            message = CreateEmpty(receivedAtUtc);
            errorMessage = "Push payload is empty.";
            return false;
        }

        if (utf8Json.Length > MaxPayloadBytes)
        {
            message = CreateEmpty(receivedAtUtc);
            errorMessage = $"Push payload exceeds {MaxPayloadBytes} bytes.";
            return false;
        }

        string rawJson = Encoding.UTF8.GetString(utf8Json);
        return TryParseCore(rawJson, receivedAtUtc ?? DateTimeOffset.UtcNow, out message, out _, out errorMessage);
    }

    /// <summary>Parses a JSON string APNs or FCM push payload into a <see cref="PushNotificationMessage"/>.</summary>
    public static bool TryParse(
        string? json,
        out PushNotificationMessage message,
        out string? errorMessage,
        DateTimeOffset? receivedAtUtc = null)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            message = CreateEmpty(receivedAtUtc);
            errorMessage = "Push payload is empty.";
            return false;
        }

        if (Encoding.UTF8.GetByteCount(json) > MaxPayloadBytes)
        {
            message = CreateEmpty(receivedAtUtc);
            errorMessage = $"Push payload exceeds {MaxPayloadBytes} bytes.";
            return false;
        }

        return TryParseCore(json, receivedAtUtc ?? DateTimeOffset.UtcNow, out message, out _, out errorMessage);
    }

    /// <summary>Parses an APNs/FCM notification tap envelope (including optional <c>actionIdentifier</c> and <c>userInfo</c>).</summary>
    public static bool TryParseTap(
        string? json,
        bool isColdStart,
        out PushNotificationTap tap,
        out string? errorMessage,
        DateTimeOffset? receivedAtUtc = null)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            tap = default;
            errorMessage = "Push tap payload is empty.";
            return false;
        }

        if (Encoding.UTF8.GetByteCount(json) > MaxPayloadBytes)
        {
            tap = default;
            errorMessage = $"Push payload exceeds {MaxPayloadBytes} bytes.";
            return false;
        }

        if (!TryParseCore(json, receivedAtUtc ?? DateTimeOffset.UtcNow, out PushNotificationMessage msg, out string? actionId, out errorMessage))
        {
            tap = default;
            return false;
        }

        tap = new PushNotificationTap(msg, actionId, isColdStart);
        return true;
    }

    private static bool TryParseCore(
        string rawJson,
        DateTimeOffset now,
        out PushNotificationMessage message,
        out string? actionIdentifier,
        out string? errorMessage)
    {
        actionIdentifier = null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(rawJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                message = CreateEmpty(now);
                errorMessage = "Push payload root must be a JSON object.";
                return false;
            }

            JsonElement root = doc.RootElement;
            string? outerIdentifier = TryGetString(root, "identifier");
            actionIdentifier = TryGetString(root, "actionIdentifier");

            JsonElement payload = root;
            if (root.TryGetProperty("userInfo", out JsonElement userInfo) && userInfo.ValueKind == JsonValueKind.Object)
            {
                payload = userInfo;
            }

            string? messageId = TryGetString(payload, "messageId")
                ?? TryGetString(payload, "google.message_id")
                ?? TryGetString(payload, "gcm.message_id")
                ?? TryGetString(payload, "ravia_push_message_id")
                ?? outerIdentifier;

            string? title = TryGetString(payload, "title");
            string? body = TryGetString(payload, "body");
            string? subtitle = TryGetString(payload, "subtitle");
            string? category = TryGetString(payload, "category");
            int? badge = TryGetInt(payload, "badge");
            string? sound = TryGetString(payload, "sound");
            bool isSilent = TryGetBool(payload, "isSilent") ?? false;
            var data = new Dictionary<string, string>(StringComparer.Ordinal);

            // APNs "aps" dictionary
            if (payload.TryGetProperty("aps", out JsonElement aps) && aps.ValueKind == JsonValueKind.Object)
            {
                if (aps.TryGetProperty("alert", out JsonElement alert))
                {
                    if (alert.ValueKind == JsonValueKind.String)
                    {
                        body ??= alert.GetString();
                    }
                    else if (alert.ValueKind == JsonValueKind.Object)
                    {
                        title ??= TryGetString(alert, "title");
                        subtitle ??= TryGetString(alert, "subtitle");
                        body ??= TryGetString(alert, "body");
                    }
                }

                badge ??= TryGetInt(aps, "badge");
                category ??= TryGetString(aps, "category");
                if (aps.TryGetProperty("sound", out JsonElement apsSound))
                {
                    if (apsSound.ValueKind == JsonValueKind.String)
                    {
                        sound ??= apsSound.GetString();
                    }
                    else if (apsSound.ValueKind == JsonValueKind.Object)
                    {
                        sound ??= TryGetString(apsSound, "name");
                    }
                }

                int? contentAvailable = TryGetInt(aps, "content-available");
                if (contentAvailable == 1 && title is null && body is null)
                {
                    isSilent = true;
                }
            }

            // FCM "notification" sub-object
            if (payload.TryGetProperty("notification", out JsonElement notif) && notif.ValueKind == JsonValueKind.Object)
            {
                title ??= TryGetString(notif, "title");
                body ??= TryGetString(notif, "body");
                sound ??= TryGetString(notif, "sound");
            }

            // FCM "data" sub-object
            if (payload.TryGetProperty("data", out JsonElement dataObj) && dataObj.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty prop in dataObj.EnumerateObject())
                {
                    data[prop.Name] = ElementToString(prop.Value);
                }
            }

            // Additional top-level custom keys (standard in APNs userInfo and flattened Android Intent extras)
            foreach (JsonProperty prop in payload.EnumerateObject())
            {
                if (IsReservedEnvelopeKey(prop.Name))
                {
                    continue;
                }

                if (!data.ContainsKey(prop.Name))
                {
                    data[prop.Name] = ElementToString(prop.Value);
                }
            }

            if (messageId is null && data.TryGetValue("messageId", out string? dataMsgId))
            {
                messageId = dataMsgId;
            }

            if (!isSilent && title is null && body is null && data.Count > 0)
            {
                isSilent = true;
            }

            IReadOnlyDictionary<string, string> readOnlyData = data.Count == 0
                ? s_emptyData
                : new ReadOnlyDictionary<string, string>(data);

            message = new PushNotificationMessage(
                messageId,
                title,
                body,
                subtitle,
                category,
                badge,
                sound,
                isSilent,
                readOnlyData,
                rawJson,
                now);
            errorMessage = null;
            return true;
        }
        catch (JsonException ex)
        {
            message = CreateEmpty(now);
            errorMessage = $"Malformed push payload JSON: {ex.Message}";
            return false;
        }
    }

    private static bool IsReservedEnvelopeKey(string name) => name is
        "aps" or "notification" or "data" or "messageId" or "title" or "body" or "subtitle" or
        "category" or "badge" or "sound" or "isSilent" or "identifier" or "actionIdentifier" or "userInfo";

    private static string? TryGetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out JsonElement el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    private static int? TryGetInt(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out JsonElement el))
        {
            return null;
        }

        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int value))
        {
            return value;
        }

        if (el.ValueKind == JsonValueKind.String &&
            int.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            return parsed;
        }

        return null;
    }

    private static bool? TryGetBool(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out JsonElement el))
        {
            return null;
        }

        return el.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    private static string ElementToString(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.String => el.GetString() ?? string.Empty,
        JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
        _ => el.GetRawText(),
    };

    private static PushNotificationMessage CreateEmpty(DateTimeOffset? now) =>
        new(null, null, null, null, null, null, null, false, s_emptyData, "{}", now ?? DateTimeOffset.UtcNow);
}

/// <summary>
/// Thread-safe, bounded cold-start / unsubscribed notification tap buffer (FIFO cap <see cref="MaxBufferedTaps"/> = 16,
/// recent-ID deduplication window <see cref="MaxSeenIds"/> = 64). Strictly pull-only via
/// <see cref="TryTakeNext"/> so subscribing to <see cref="IPushNotificationService.NotificationTapped"/> never triggers
/// synchronous re-entrancy.
/// </summary>
public sealed class PushLaunchTapBuffer
{
    /// <summary>Maximum number of queued notification taps retained before dropping the oldest.</summary>
    public const int MaxBufferedTaps = 16;

    /// <summary>Maximum number of recently seen notification keys retained for deduplication.</summary>
    public const int MaxSeenIds = 64;

    private readonly Lock _lock = new();
    private readonly Queue<PushNotificationTap> _queue = new();
    private readonly HashSet<string> _seenKeys = new(StringComparer.Ordinal);
    private readonly Queue<string> _seenOrder = new();

    /// <summary>Current number of buffered taps awaiting <see cref="TryTakeNext"/>.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _queue.Count;
            }
        }
    }

    /// <summary>
    /// Marks <paramref name="tap"/> as seen and enqueues it if not already seen. Returns <c>false</c> for duplicates.
    /// </summary>
    public bool TryEnqueue(PushNotificationTap tap)
    {
        string key = BuildDedupKey(tap);
        lock (_lock)
        {
            if (!TryRecordKeyLocked(key))
            {
                return false;
            }

            while (_queue.Count >= MaxBufferedTaps)
            {
                _ = _queue.Dequeue();
            }

            _queue.Enqueue(tap);
            return true;
        }
    }

    /// <summary>
    /// Marks <paramref name="tap"/> as delivered directly to a live subscriber so duplicate cold-start/delegate
    /// delivery is suppressed. Returns <c>false</c> if this tap was already seen.
    /// </summary>
    public bool TryMarkDelivered(PushNotificationTap tap)
    {
        string key = BuildDedupKey(tap);
        lock (_lock)
        {
            return TryRecordKeyLocked(key);
        }
    }

    /// <summary>Dequeues the oldest buffered tap, or returns <c>false</c> when empty.</summary>
    public bool TryTakeNext(out PushNotificationTap tap)
    {
        lock (_lock)
        {
            if (_queue.Count > 0)
            {
                tap = _queue.Dequeue();
                return true;
            }
        }

        tap = default;
        return false;
    }

    /// <summary>Clears all queued taps and deduplication history.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _queue.Clear();
            _seenKeys.Clear();
            _seenOrder.Clear();
        }
    }

    private bool TryRecordKeyLocked(string key)
    {
        if (!_seenKeys.Add(key))
        {
            return false;
        }

        _seenOrder.Enqueue(key);
        while (_seenOrder.Count > MaxSeenIds)
        {
            string oldest = _seenOrder.Dequeue();
            _ = _seenKeys.Remove(oldest);
        }

        return true;
    }

    private static string BuildDedupKey(PushNotificationTap tap)
    {
        if (!string.IsNullOrWhiteSpace(tap.Message.MessageId))
        {
            return string.Concat("id:", tap.Message.MessageId, "|", tap.ActionIdentifier ?? string.Empty);
        }

        return string.Concat(
            "raw:",
            tap.Message.Title ?? string.Empty,
            "|",
            tap.Message.Body ?? string.Empty,
            "|",
            tap.Message.RawPayloadJson,
            "|",
            tap.ActionIdentifier ?? string.Empty);
    }
}
