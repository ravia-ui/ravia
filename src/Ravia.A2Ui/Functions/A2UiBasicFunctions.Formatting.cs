using System.Globalization;
using System.Text;

namespace Ravia.A2Ui;

/// <summary>
/// A2UI v1.0 Basic Catalog formatting functions: <c>formatString</c>, <c>formatNumber</c>,
/// <c>formatCurrency</c>, <c>formatDate</c>, and <c>pluralize</c>.
/// Fully safe under NativeAOT <c>&lt;InvariantGlobalization&gt;true&lt;/InvariantGlobalization&gt;</c>.
/// </summary>
internal static class A2UiBasicFormattingFunctions
{
    private static readonly Dictionary<string, string> s_iso4217Symbols = new(StringComparer.OrdinalIgnoreCase)
    {
        ["USD"] = "$",
        ["EUR"] = "€",
        ["GBP"] = "£",
        ["JPY"] = "¥",
        ["CNY"] = "¥",
        ["CHF"] = "CHF ",
        ["CAD"] = "CA$",
        ["AUD"] = "A$",
        ["PLN"] = "zł ",
        ["SEK"] = "kr ",
        ["NOK"] = "kr ",
        ["DKK"] = "kr ",
        ["INR"] = "₹",
        ["BRL"] = "R$",
        ["MXN"] = "MX$",
        ["KRW"] = "₩",
    };

    private static readonly string[] s_shortMonths =
        ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    internal static void RegisterAll(A2UiFunctionRegistry registry)
    {
        registry.Register(new FormatStringFunction());
        registry.Register(new FormatNumberFunction());
        registry.Register(new FormatCurrencyFunction());
        registry.Register(new FormatDateFunction());
        registry.Register(new PluralizeFunction());
    }

    internal static CultureInfo ResolveCultureSafe(string? locale)
    {
        if (string.IsNullOrWhiteSpace(locale))
        {
            return CultureInfo.InvariantCulture;
        }

        try
        {
            return CultureInfo.GetCultureInfo(locale, predefinedOnly: true);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    private sealed class FormatStringFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "formatString",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOrAgent,
            RequiresUserActivation: false,
            Description: "Interpolates ${/path} and ${fn(...)} expressions inside a template string.",
            ReturnType: "string");

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context)
        {
            A2UiFunctionResult valRes = context.EvaluateArg(args, "value");
            if (valRes.HasError)
            {
                return valRes;
            }

            string template = valRes.Value.ToDisplayString();
            if (template.IndexOf('$') < 0)
            {
                return A2UiFunctionResult.FromValue(A2UiValue.FromString(template));
            }

            var sb = new StringBuilder(template.Length + 16);
            int i = 0;
            while (i < template.Length)
            {
                if (template[i] == '\\' && i + 2 < template.Length && template[i + 1] == '$' && template[i + 2] == '{')
                {
                    sb.Append("${");
                    i += 3;
                    continue;
                }

                if (template[i] == '$' && i + 1 < template.Length && template[i + 1] == '{')
                {
                    int close = FindMatchingCloseBrace(template, i + 2);
                    if (close > i + 1)
                    {
                        string expr = template.Substring(i + 2, close - (i + 2)).Trim();
                        string evaluated = EvaluateInlineExpression(expr, in context);
                        sb.Append(evaluated);
                        i = close + 1;
                        continue;
                    }
                }

                sb.Append(template[i++]);
            }

            return A2UiFunctionResult.FromValue(A2UiValue.FromString(sb.ToString()));
        }

        private static int FindMatchingCloseBrace(string s, int start)
        {
            int depth = 1;
            bool inSingle = false;
            bool inDouble = false;
            for (int i = start; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && (inSingle || inDouble))
                {
                    i++;
                    continue;
                }

                if (c == '\'' && !inDouble)
                {
                    inSingle = !inSingle;
                    continue;
                }

                if (c == '"' && !inSingle)
                {
                    inDouble = !inDouble;
                    continue;
                }

                if (inSingle || inDouble)
                {
                    continue;
                }

                if (c == '{')
                {
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        private static string EvaluateInlineExpression(string expr, in A2UiEvalContext context)
        {
            if (string.IsNullOrEmpty(expr))
            {
                return string.Empty;
            }

            int openParen = expr.IndexOf('(');
            if (openParen > 0 && expr[expr.Length - 1] == ')')
            {
                string fnName = expr.Substring(0, openParen).Trim();
                string argsText = expr.Substring(openParen + 1, expr.Length - openParen - 2);
                A2UiNamedArg[] parsedArgs = ParseInlineCallArgs(argsText);
                var call = new A2UiFunctionCall(fnName, null, parsedArgs);
                A2UiFunctionResult callRes = A2UiExpressionEvaluator.EvaluateCall(call, in context);
                return callRes.HasError ? string.Empty : callRes.Value.ToDisplayString();
            }

            if (context.DataModel.TryGetValue(expr, out A2UiValue v, out _, context.ScopePrefix))
            {
                return v.ToDisplayString();
            }

            return string.Empty;
        }

        private static A2UiNamedArg[] ParseInlineCallArgs(string argsText)
        {
            if (string.IsNullOrWhiteSpace(argsText))
            {
                return Array.Empty<A2UiNamedArg>();
            }

            var list = new List<A2UiNamedArg>(4);
            int start = 0;
            int parenDepth = 0;
            bool inSingle = false;
            bool inDouble = false;
            for (int i = 0; i <= argsText.Length; i++)
            {
                if (i < argsText.Length)
                {
                    char c = argsText[i];
                    if (c == '\\' && (inSingle || inDouble))
                    {
                        i++;
                        continue;
                    }

                    if (c == '\'' && !inDouble)
                    {
                        inSingle = !inSingle;
                        continue;
                    }

                    if (c == '"' && !inSingle)
                    {
                        inDouble = !inDouble;
                        continue;
                    }

                    if (inSingle || inDouble)
                    {
                        continue;
                    }

                    if (c == '(')
                    {
                        parenDepth++;
                        continue;
                    }

                    if (c == ')')
                    {
                        parenDepth--;
                        continue;
                    }

                    if (c != ',' || parenDepth != 0)
                    {
                        continue;
                    }
                }

                string part = argsText.Substring(start, i - start).Trim();
                start = i + 1;
                if (part.Length == 0)
                {
                    continue;
                }

                int colon = FindTopLevelColon(part);
                if (colon > 0)
                {
                    string key = part.Substring(0, colon).Trim();
                    string valText = part.Substring(colon + 1).Trim();
                    list.Add(new A2UiNamedArg(key, ParseInlineToken(valText)));
                }
                else
                {
                    list.Add(new A2UiNamedArg("value", ParseInlineToken(part)));
                }
            }

            return list.ToArray();
        }

        private static int FindTopLevelColon(string part)
        {
            bool inSingle = false;
            bool inDouble = false;
            int paren = 0;
            for (int i = 0; i < part.Length; i++)
            {
                char c = part[i];
                if (c == '\'' && !inDouble) inSingle = !inSingle;
                else if (c == '"' && !inSingle) inDouble = !inDouble;
                else if (!inSingle && !inDouble)
                {
                    if (c == '(') paren++;
                    else if (c == ')') paren--;
                    else if (c == ':' && paren == 0) return i;
                }
            }

            return -1;
        }

        private static A2UiDynamicValue ParseInlineToken(string token)
        {
            if (token.Length >= 2 &&
                ((token[0] == '\'' && token[token.Length - 1] == '\'') ||
                 (token[0] == '"' && token[token.Length - 1] == '"')))
            {
                return A2UiDynamicValue.FromLiteral(A2UiValue.FromString(token.Substring(1, token.Length - 2)));
            }

            if (string.Equals(token, "true", StringComparison.Ordinal))
            {
                return A2UiDynamicValue.FromLiteral(A2UiValue.True);
            }

            if (string.Equals(token, "false", StringComparison.Ordinal))
            {
                return A2UiDynamicValue.FromLiteral(A2UiValue.False);
            }

            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
            {
                return A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(num));
            }

            return A2UiDynamicValue.FromPath(token);
        }
    }

    private sealed class FormatNumberFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "formatNumber",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOrAgent,
            RequiresUserActivation: false,
            Description: "Formats a number with optional decimal precision, grouping, and locale.",
            ReturnType: "string");

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context)
        {
            A2UiFunctionResult valRes = context.EvaluateArg(args, "value");
            if (valRes.HasError || !valRes.Value.TryGetNumber(out double num))
            {
                return A2UiFunctionResult.FromValue(A2UiValue.EmptyString);
            }

            A2UiFunctionResult decRes = context.EvaluateArg(args, "decimals");
            A2UiFunctionResult grpRes = context.EvaluateArg(args, "grouping");
            A2UiFunctionResult locRes = context.EvaluateArg(args, "locale");

            bool grouping = grpRes.HasError || grpRes.Value.IsNullOrUndefined || grpRes.Value.ToBoolean(context.DataModel);
            CultureInfo culture = ResolveCultureSafe(locRes.HasError ? null : locRes.Value.StringValue);

            string formatted;
            if (!decRes.HasError && decRes.Value.TryGetNumber(out double decNum))
            {
                int decimals = Math.Clamp((int)Math.Round(decNum), 0, 12);
                string fmt = (grouping ? "N" : "F") + decimals.ToString(CultureInfo.InvariantCulture);
                formatted = num.ToString(fmt, culture);
            }
            else
            {
                formatted = grouping ? num.ToString("#,##0.######", culture) : num.ToString("G", culture);
            }

            return A2UiFunctionResult.FromValue(A2UiValue.FromString(formatted));
        }
    }

    private sealed class FormatCurrencyFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "formatCurrency",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOrAgent,
            RequiresUserActivation: false,
            Description: "Formats a monetary value with ISO 4217 currency symbol and decimals.",
            ReturnType: "string");

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context)
        {
            A2UiFunctionResult valRes = context.EvaluateArg(args, "value");
            if (valRes.HasError || !valRes.Value.TryGetNumber(out double num))
            {
                return A2UiFunctionResult.FromValue(A2UiValue.EmptyString);
            }

            A2UiFunctionResult curRes = context.EvaluateArg(args, "currency");
            string currency = curRes.HasError || string.IsNullOrWhiteSpace(curRes.Value.StringValue)
                ? "USD"
                : curRes.Value.StringValue.Trim().ToUpperInvariant();

            A2UiFunctionResult decRes = context.EvaluateArg(args, "decimals");
            int defaultDecimals = string.Equals(currency, "JPY", StringComparison.Ordinal) ||
                                  string.Equals(currency, "KRW", StringComparison.Ordinal) ? 0 : 2;
            int decimals = !decRes.HasError && decRes.Value.TryGetNumber(out double d)
                ? Math.Clamp((int)Math.Round(d), 0, 6)
                : defaultDecimals;

            A2UiFunctionResult grpRes = context.EvaluateArg(args, "grouping");
            bool grouping = grpRes.HasError || grpRes.Value.IsNullOrUndefined || grpRes.Value.ToBoolean(context.DataModel);

            A2UiFunctionResult locRes = context.EvaluateArg(args, "locale");
            CultureInfo culture = ResolveCultureSafe(locRes.HasError ? null : locRes.Value.StringValue);

            string prefix = s_iso4217Symbols.TryGetValue(currency, out string? sym) ? sym : currency + " ";
            bool negative = num < 0d;
            double absVal = Math.Abs(num);
            string fmt = (grouping ? "N" : "F") + decimals.ToString(CultureInfo.InvariantCulture);
            string digits = absVal.ToString(fmt, culture);
            string result = negative ? "-" + prefix + digits : prefix + digits;
            return A2UiFunctionResult.FromValue(A2UiValue.FromString(result));
        }
    }

    private sealed class FormatDateFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "formatDate",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOrAgent,
            RequiresUserActivation: false,
            Description: "Formats an ISO 8601 date/time string or epoch timestamp.",
            ReturnType: "string");

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context)
        {
            A2UiFunctionResult valRes = context.EvaluateArg(args, "value");
            if (valRes.HasError || valRes.Value.IsNullOrUndefined)
            {
                return A2UiFunctionResult.FromValue(A2UiValue.EmptyString);
            }

            if (!TryParseDateTime(in valRes.Value, out DateTimeOffset dto))
            {
                return A2UiFunctionResult.FromValue(A2UiValue.FromString(valRes.Value.ToDisplayString()));
            }

            A2UiFunctionResult fmtRes = context.EvaluateArg(args, "format");
            A2UiFunctionResult locRes = context.EvaluateArg(args, "locale");
            CultureInfo culture = ResolveCultureSafe(locRes.HasError ? null : locRes.Value.StringValue);
            string format = fmtRes.HasError || string.IsNullOrWhiteSpace(fmtRes.Value.StringValue)
                ? "medium"
                : fmtRes.Value.StringValue.Trim();

            string formatted = format switch
            {
                "short" => dto.ToString("yyyy-MM-dd", culture),
                "medium" => $"{s_shortMonths[dto.Month - 1]} {dto.Day.ToString(CultureInfo.InvariantCulture)}, {dto.Year.ToString(CultureInfo.InvariantCulture)}",
                "long" => $"{s_shortMonths[dto.Month - 1]} {dto.Day.ToString(CultureInfo.InvariantCulture)}, {dto.Year.ToString(CultureInfo.InvariantCulture)} {dto.ToString("HH:mm", CultureInfo.InvariantCulture)}",
                "time" => dto.ToString("HH:mm", culture),
                _ => FormatCustomSafe(dto, format, culture),
            };

            return A2UiFunctionResult.FromValue(A2UiValue.FromString(formatted));
        }

        private static bool TryParseDateTime(in A2UiValue val, out DateTimeOffset dto)
        {
            if (val.Kind == A2UiValueKind.Number && double.IsFinite(val.NumberValue))
            {
                double minMs = DateTimeOffset.MinValue.ToUnixTimeMilliseconds();
                double maxMs = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();
                if (val.NumberValue < minMs || val.NumberValue > maxMs)
                {
                    dto = default;
                    return false;
                }

                long ms = (long)val.NumberValue;
                dto = DateTimeOffset.FromUnixTimeMilliseconds(ms);
                return true;
            }

            if (val.Kind == A2UiValueKind.String && !string.IsNullOrWhiteSpace(val.StringValue))
            {
                if (DateTimeOffset.TryParse(
                        val.StringValue,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                        out dto))
                {
                    return true;
                }
            }

            dto = default;
            return false;
        }

        private static string FormatCustomSafe(DateTimeOffset dto, string format, CultureInfo culture)
        {
            try
            {
                return dto.ToString(format, culture);
            }
            catch (FormatException)
            {
                return dto.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
        }
    }

    private sealed class PluralizeFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "pluralize",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOrAgent,
            RequiresUserActivation: false,
            Description: "Selects a localized plural text form based on a numeric count.",
            ReturnType: "string");

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context)
        {
            A2UiFunctionResult valRes = context.EvaluateArg(args, "value");
            if (valRes.HasError || !valRes.Value.TryGetNumber(out double count))
            {
                count = 0d;
            }

            string selectedKey = count switch
            {
                0d when context.TryGetArg(args, "zero", out _) => "zero",
                1d when context.TryGetArg(args, "one", out _) => "one",
                2d when context.TryGetArg(args, "two", out _) => "two",
                _ => "other",
            };

            A2UiFunctionResult formRes = context.EvaluateArg(args, selectedKey);
            if (formRes.HasError || formRes.Value.IsNullOrUndefined)
            {
                formRes = context.EvaluateArg(args, "other");
            }

            return formRes.HasError
                ? A2UiFunctionResult.FromValue(A2UiValue.EmptyString)
                : A2UiFunctionResult.FromValue(A2UiValue.FromString(formRes.Value.ToDisplayString()));
        }
    }
}
