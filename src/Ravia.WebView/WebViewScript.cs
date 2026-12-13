using System.Globalization;
using System.Text;

namespace Ravia.WebView;

/// <summary>Builders for the scripts Ravia injects into pages (string literals, bridge shim, native → page messages).</summary>
public static class WebViewScript
{
    /// <summary>Name of the page-visible bridge object (<c>window.ravia</c>) and of the Android web message listener.</summary>
    public const string BridgeObjectName = "ravia";

    /// <summary>DOM event dispatched on <c>window</c> for native → page messages.</summary>
    public const string MessageEventName = "ravia-message";

    /// <summary>WebKit script message handler name used by the Apple shim.</summary>
    public const string AppleHandlerName = "raviaBridge";

    /// <summary>
    /// Encodes <paramref name="value"/> as a double-quoted JavaScript (and JSON) string literal. Escapes quotes, backslash,
    /// control characters, U+2028/U+2029 and <c>&lt;</c> (so <c>&lt;/script&gt;</c> can never terminate an inline script).
    /// </summary>
    public static string EncodeJsStringLiteral(string? value)
    {
        value ??= string.Empty;
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (char c in value)
        {
            switch (c)
            {
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                case '<':
                case '>':
                case '&':
                case '\'':
                case '\u2028':
                case '\u2029':
                    AppendUnicodeEscape(sb, c);
                    break;
                default:
                    if (c < 0x20 || c == 0x7F)
                    {
                        AppendUnicodeEscape(sb, c);
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>
    /// Builds the Apple document-start shim (page world, main frame only): defines a frozen, non-writable
    /// <c>window.ravia</c> only when <c>location.origin</c> is in <paramref name="normalizedOrigins"/>; otherwise it does
    /// nothing. Returns an empty string when the allowlist is empty (no bridge).
    /// </summary>
    public static string BuildAppleBootstrapScript(IReadOnlyList<string> normalizedOrigins)
    {
        ArgumentNullException.ThrowIfNull(normalizedOrigins);
        if (normalizedOrigins.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(256);
        sb.Append("(function(){'use strict';var allowed=[");
        for (int i = 0; i < normalizedOrigins.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }

            sb.Append(EncodeJsStringLiteral(normalizedOrigins[i]));
        }

        sb.Append("];if(allowed.indexOf(String(location.origin))<0||window.top!==window){return;}")
            .Append("var w=window.webkit,h=w&&w.messageHandlers&&w.messageHandlers.").Append(AppleHandlerName).Append(";if(!h){return;}")
            .Append("var post=h.postMessage.bind(h);")
            .Append("var api=Object.freeze({postMessage:function(m){post(String(m));}});")
            .Append("Object.defineProperty(window,").Append(EncodeJsStringLiteral(BridgeObjectName))
            .Append(",{value:api,writable:false,configurable:false,enumerable:false});})();");
        return sb.ToString();
    }

    /// <summary>Builds <c>window.dispatchEvent(new MessageEvent('ravia-message',{data:&lt;literal&gt;}))</c>.</summary>
    public static string BuildPostMessageScript(string message) =>
        string.Concat(
            "window.dispatchEvent(new MessageEvent(",
            EncodeJsStringLiteral(MessageEventName),
            ",{data:",
            EncodeJsStringLiteral(message),
            "}));");

    /// <summary>
    /// Builds the origin-pinned native → page message script: it dispatches the <c>ravia-message</c> event only when it
    /// runs in the top frame <b>and</b> <c>location.origin</c> still equals <paramref name="expectedOrigin"/>. This closes
    /// the race where the page navigates to another origin between the native origin check and script execution. The
    /// check reads only the <c>[LegacyUnforgeable]</c> <c>window.top</c> and <c>location.origin</c> and compares with a
    /// strict <c>!==</c> against a string literal: it never calls a page-replaceable global such as <c>String</c>.
    /// </summary>
    /// <param name="message">Message string delivered as <c>event.data</c>.</param>
    /// <param name="expectedOrigin">Normalized allowlisted origin the native side checked (<c>scheme://host[:port]</c>).</param>
    public static string BuildPostMessageScript(string message, string expectedOrigin)
    {
        ArgumentNullException.ThrowIfNull(expectedOrigin);
        return string.Concat(
            "(function(){'use strict';if(window.top!==window||location.origin!==",
            EncodeJsStringLiteral(expectedOrigin),
            "){return;}",
            BuildPostMessageScript(message),
            "})();");
    }

    private static void AppendUnicodeEscape(StringBuilder sb, char c) =>
        sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
}
