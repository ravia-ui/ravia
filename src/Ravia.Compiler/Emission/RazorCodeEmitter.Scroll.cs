using System.Globalization;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private bool TryParseScrollViewControllerAttr(RazorAttributeNode attr, ref string? controllerExpr)
    {
        if (!string.Equals(attr.Name, "Controller", StringComparison.Ordinal))
        {
            return false;
        }

        string trimmed = attr.Value.Trim();
        if (attr.ValueKind != RazorAttributeValueKind.Expression || trimmed.Length == 0)
        {
            _diagnostics.Add(new RazorDiagnosticInfo(
                "RAV004",
                attr.Span,
                "'<ScrollView>' attribute 'Controller' requires a C# expression (for example, Controller=\"@_scroll\")."));
            return true;
        }

        if (RazorLexer.ContainsForbiddenJsInterop(trimmed, out string jsToken, out _, out _))
        {
            _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
            return true;
        }

        controllerExpr = trimmed;
        return true;
    }

    private bool TryParseScrollbarVisibilityAttr(RazorAttributeNode attr, ref string? scrollbarVisibilityExpr)
    {
        if (!string.Equals(attr.Name, "ScrollbarVisibility", StringComparison.Ordinal))
        {
            return false;
        }

        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            string trimmed = attr.Value.Trim();
            if (trimmed.Length == 0)
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, "'<ScrollView>' attribute 'ScrollbarVisibility' cannot be empty."));
                return true;
            }

            if (RazorLexer.ContainsForbiddenJsInterop(trimmed, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
                return true;
            }

            scrollbarVisibilityExpr = trimmed;
            return true;
        }

        string normalized = attr.Value.Trim();
        if (normalized.StartsWith("ScrollbarVisibility.", StringComparison.Ordinal))
        {
            normalized = normalized.Substring("ScrollbarVisibility.".Length);
        }

        scrollbarVisibilityExpr = normalized switch
        {
            "Always" => "global::Ravia.ScrollbarVisibility.Always",
            "Auto" => "global::Ravia.ScrollbarVisibility.Auto",
            "Never" => "global::Ravia.ScrollbarVisibility.Never",
            _ => ReportBadEnum(attr, "ScrollbarVisibility", "ScrollView", "Always, Auto, Never", "global::Ravia.ScrollbarVisibility.Always"),
        };
        return true;
    }

    private bool TryParseVirtualizeEnsureVisibleAttr(
        RazorAttributeNode attr,
        ref string? ensureVisibleIndexExpr,
        ref string? ensureVisibleMarginExpr,
        ref string? ensureVisibleKeyExpr)
    {
        if (string.Equals(attr.Name, "EnsureVisibleIndex", StringComparison.Ordinal))
        {
            ensureVisibleIndexExpr = ParseSignedIntAttr(attr, "EnsureVisibleIndex", "Virtualize", defaultExpr: "-1");
            return true;
        }

        if (string.Equals(attr.Name, "EnsureVisibleMargin", StringComparison.Ordinal))
        {
            ensureVisibleMarginExpr = ParseNonNegativeFloatAttr(attr, "EnsureVisibleMargin", "Virtualize", defaultExpr: "0f");
            return true;
        }

        if (string.Equals(attr.Name, "EnsureVisibleKey", StringComparison.Ordinal))
        {
            ensureVisibleKeyExpr = ParseSignedIntAttr(attr, "EnsureVisibleKey", "Virtualize", defaultExpr: "0");
            return true;
        }

        return false;
    }

    private void AppendVirtualizeEnsureVisibleArgs(
        string? ensureVisibleIndexExpr,
        string? ensureVisibleMarginExpr,
        string? ensureVisibleKeyExpr)
    {
        if (ensureVisibleIndexExpr is null && ensureVisibleMarginExpr is null && ensureVisibleKeyExpr is null)
        {
            return;
        }

        _renderBody.Append(", ").Append(ensureVisibleIndexExpr ?? "-1")
            .Append(", ").Append(ensureVisibleMarginExpr ?? "0f")
            .Append(", ").Append(ensureVisibleKeyExpr ?? "0");
    }

    private string ParseSignedIntAttr(RazorAttributeNode attr, string attrName, string tagName, string defaultExpr)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            string trimmed = attr.Value.Trim();
            if (trimmed.Length == 0)
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"'<{tagName}>' attribute '{attrName}' cannot be empty."));
                return defaultExpr;
            }

            if (RazorLexer.ContainsForbiddenJsInterop(trimmed, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
                return defaultExpr;
            }

            return trimmed;
        }

        if (int.TryParse(attr.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
        {
            return v.ToString(CultureInfo.InvariantCulture);
        }

        _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"Invalid integer '{attr.Value}' for '{attrName}' on '<{tagName}>'."));
        return defaultExpr;
    }

    private string ParseNonNegativeFloatAttr(RazorAttributeNode attr, string attrName, string tagName, string defaultExpr)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            string trimmed = attr.Value.Trim();
            if (trimmed.Length == 0)
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"'<{tagName}>' attribute '{attrName}' cannot be empty."));
                return defaultExpr;
            }

            if (RazorLexer.ContainsForbiddenJsInterop(trimmed, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
                return defaultExpr;
            }

            return trimmed;
        }

        if (float.TryParse(attr.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) &&
            !float.IsNaN(f) && !float.IsInfinity(f) && f >= 0f)
        {
            return StyleCodeEmitter.FormatFloat(f);
        }

        _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"Invalid non-negative number '{attr.Value}' for '{attrName}' on '<{tagName}>'."));
        return defaultExpr;
    }
}
