using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Ravia.WebView;

/// <summary>
/// Zero-reflection NativeAOT typed JSON RPC helpers for <see cref="WebViewController"/>, <see cref="IWebViewInstance"/>,
/// <see cref="WebViewMessage"/>, and <see cref="WebViewScriptResult"/> using source-generated
/// <see cref="JsonTypeInfo{T}"/> metadata.
/// </summary>
public static class WebViewJsonExtensions
{
    /// <summary>
    /// Serializes <paramref name="value"/> using <paramref name="jsonTypeInfo"/> and dispatches it to the attached
    /// allowlisted page via <see cref="WebViewController.PostMessage"/>. Short-circuits before serialization when the
    /// controller is detached or the current page origin is not allowlisted.
    /// </summary>
    public static bool PostJson<T>(this WebViewController controller, T value, JsonTypeInfo<T> jsonTypeInfo)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(jsonTypeInfo);
        IWebViewInstance? instance = controller.Instance;
        if (instance is null)
        {
            return false;
        }

        return instance.PostJson(value, jsonTypeInfo);
    }

    /// <summary>
    /// Serializes <paramref name="value"/> using <paramref name="jsonTypeInfo"/> and dispatches it to the allowlisted
    /// page via <see cref="IWebViewInstance.PostMessage"/>. Short-circuits before serialization when the instance is
    /// disposed or its current origin is not allowlisted.
    /// </summary>
    public static bool PostJson<T>(this IWebViewInstance instance, T value, JsonTypeInfo<T> jsonTypeInfo)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(jsonTypeInfo);
        if (instance is WebViewInstanceBase baseInstance && !baseInstance.CanPostMessageNow)
        {
            return false;
        }

        string json = JsonSerializer.Serialize(value, jsonTypeInfo);
        return instance.PostMessage(json);
    }

    /// <summary>
    /// Attempts to deserialize <see cref="WebViewMessage.Body"/> into <typeparamref name="T"/> using source-generated
    /// <paramref name="jsonTypeInfo"/>. Returns <c>false</c> on malformed JSON, empty body, or JSON <c>null</c>.
    /// </summary>
    public static bool TryDeserialize<T>(
        this WebViewMessage message,
        JsonTypeInfo<T> jsonTypeInfo,
        [NotNullWhen(true)] out T? value)
    {
        ArgumentNullException.ThrowIfNull(jsonTypeInfo);
        return TryDeserializeCore(message.Body, jsonTypeInfo, out value);
    }

    /// <summary>
    /// Attempts to deserialize <see cref="WebViewScriptResult.Json"/> into <typeparamref name="T"/> using
    /// source-generated <paramref name="jsonTypeInfo"/>. Returns <c>false</c> when <see cref="WebViewScriptResult.Succeeded"/>
    /// is <c>false</c>, or on malformed JSON, empty payload, or JSON <c>null</c> (including JS <c>undefined</c>).
    /// </summary>
    public static bool TryDeserialize<T>(
        this WebViewScriptResult result,
        JsonTypeInfo<T> jsonTypeInfo,
        [NotNullWhen(true)] out T? value)
    {
        ArgumentNullException.ThrowIfNull(jsonTypeInfo);
        if (!result.Succeeded)
        {
            value = default;
            return false;
        }

        return TryDeserializeCore(result.Json, jsonTypeInfo, out value);
    }

    private static bool TryDeserializeCore<T>(
        string? json,
        JsonTypeInfo<T> jsonTypeInfo,
        [NotNullWhen(true)] out T? value)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            value = default;
            return false;
        }

        try
        {
            T? parsed = JsonSerializer.Deserialize(json, jsonTypeInfo);
            if (parsed is null)
            {
                value = default;
                return false;
            }

            value = parsed;
            return true;
        }
        catch (JsonException)
        {
            value = default;
            return false;
        }
        catch (NotSupportedException)
        {
            value = default;
            return false;
        }
    }
}
