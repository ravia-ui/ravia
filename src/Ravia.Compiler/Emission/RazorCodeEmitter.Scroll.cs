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

    private string ParseBoolAttr(RazorAttributeNode attr, string attrName, string tagName)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            if (RazorLexer.ContainsForbiddenJsInterop(attr.Value, out string jsToken, out _, out _))
            {
                _diagnostics.Add(new RazorDiagnosticInfo("RAV002", attr.Span, jsToken));
            }

            return attr.Value;
        }

        if (string.Equals(attr.Value, "true", StringComparison.OrdinalIgnoreCase)) return "true";
        if (string.Equals(attr.Value, "false", StringComparison.OrdinalIgnoreCase)) return "false";

        _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"Invalid boolean '{attr.Value}' for '{attrName}' on '<{tagName}>'."));
        return "false";
    }

    private string ParseFloatAttr(RazorAttributeNode attr, string attrName, string tagName)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return attr.Value;
        }

        if (float.TryParse(attr.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) &&
            !float.IsNaN(f) && !float.IsInfinity(f) && f > 0f)
        {
            return StyleCodeEmitter.FormatFloat(f);
        }

        _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"Invalid positive number '{attr.Value}' for '{attrName}' on '<{tagName}>'."));
        return "40f";
    }

    private string ParseIntAttr(RazorAttributeNode attr, string attrName, string tagName)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return attr.Value;
        }

        if (int.TryParse(attr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v >= 0)
        {
            return v.ToString(CultureInfo.InvariantCulture);
        }

        _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"Invalid non-negative integer '{attr.Value}' for '{attrName}' on '<{tagName}>'."));
        return "3";
    }

    private string ParseShortAttr(RazorAttributeNode attr, string attrName, string tagName)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return $"(short)({attr.Value})";
        }

        if (short.TryParse(attr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out short v))
        {
            return $"(short){v.ToString(CultureInfo.InvariantCulture)}";
        }

        _diagnostics.Add(new RazorDiagnosticInfo("RAV004", attr.Span, $"Invalid integer '{attr.Value}' for '{attrName}' on '<{tagName}>'."));
        return "(short)6";
    }

    private string ParseScrollDirectionAttr(RazorAttributeNode attr)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return attr.Value;
        }

        string normalized = attr.Value.Trim();
        if (normalized.StartsWith("ScrollDirection.", StringComparison.Ordinal))
        {
            normalized = normalized.Substring("ScrollDirection.".Length);
        }

        return normalized switch
        {
            "Vertical" => "global::Ravia.ScrollDirection.Vertical",
            "Horizontal" => "global::Ravia.ScrollDirection.Horizontal",
            "Both" => "global::Ravia.ScrollDirection.Both",
            _ => ReportBadEnum(attr, "Direction", "ScrollView", "Vertical, Horizontal, Both", "global::Ravia.ScrollDirection.Vertical"),
        };
    }

    private string ParseOrientationAttr(RazorAttributeNode attr)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return attr.Value;
        }

        string normalized = attr.Value.Trim();
        if (normalized.StartsWith("Orientation.", StringComparison.Ordinal))
        {
            normalized = normalized.Substring("Orientation.".Length);
        }

        return normalized switch
        {
            "Vertical" => "global::Ravia.Orientation.Vertical",
            "Horizontal" => "global::Ravia.Orientation.Horizontal",
            _ => ReportBadEnum(attr, "Orientation", "Virtualize", "Vertical, Horizontal", "global::Ravia.Orientation.Vertical"),
        };
    }

    private string ParseOverlayPlacementAttr(RazorAttributeNode attr, string tagName)
    {
        if (attr.ValueKind == RazorAttributeValueKind.Expression)
        {
            return attr.Value;
        }

        return attr.Value switch
        {
            "BottomStart" or "Bottom" => "global::Ravia.OverlayPlacement.BottomStart",
            "BottomCenter" => "global::Ravia.OverlayPlacement.BottomCenter",
            "BottomEnd" => "global::Ravia.OverlayPlacement.BottomEnd",
            "TopStart" or "Top" => "global::Ravia.OverlayPlacement.TopStart",
            "TopCenter" => "global::Ravia.OverlayPlacement.TopCenter",
            "TopEnd" => "global::Ravia.OverlayPlacement.TopEnd",
            "LeftCenter" or "Left" => "global::Ravia.OverlayPlacement.LeftCenter",
            "RightCenter" or "Right" => "global::Ravia.OverlayPlacement.RightCenter",
            "ViewportCenter" => "global::Ravia.OverlayPlacement.ViewportCenter",
            "ViewportBottom" => "global::Ravia.OverlayPlacement.ViewportBottom",
            _ => ReportBadEnum(attr, "Placement", tagName, "BottomStart, BottomCenter, BottomEnd, TopStart, TopCenter, TopEnd, LeftCenter, RightCenter, ViewportCenter, ViewportBottom", "global::Ravia.OverlayPlacement.BottomStart"),
        };
    }

    private string ReportBadEnum(RazorAttributeNode attr, string attrName, string tagName, string allowed, string fallback)
    {
        _diagnostics.Add(new RazorDiagnosticInfo(
            "RAV004",
            attr.Span,
            $"Invalid '{attrName}' value '{attr.Value}' on '<{tagName}>' (expected one of: {allowed})."));
        return fallback;
    }
}
