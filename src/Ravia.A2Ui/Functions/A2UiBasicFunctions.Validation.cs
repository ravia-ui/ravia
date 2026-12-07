using System.Globalization;
using System.Text.RegularExpressions;

namespace Ravia.A2Ui;

/// <summary>
/// A2UI v1.0 Basic Catalog validation functions: <c>required</c>, <c>regex</c>, <c>length</c>, <c>numeric</c>, <c>email</c>.
/// </summary>
internal static class A2UiBasicValidationFunctions
{
    internal static void RegisterAll(A2UiFunctionRegistry registry)
    {
        registry.Register(new RequiredFunction());
        registry.Register(new RegexFunction());
        registry.Register(new LengthFunction());
        registry.Register(new NumericFunction());
        registry.Register(new EmailFunction());
    }

    private sealed class RequiredFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "required",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOrAgent,
            RequiresUserActivation: false,
            Description: "Checks that a value is present and non-empty.",
            ReturnType: "ValidationResult");

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context)
        {
            A2UiFunctionResult valRes = context.EvaluateArg(args, "value");
            if (valRes.HasError)
            {
                return valRes;
            }

            A2UiValue v = valRes.Value;
            bool ok = v.Kind switch
            {
                A2UiValueKind.Undefined or A2UiValueKind.Null => false,
                A2UiValueKind.String => !string.IsNullOrWhiteSpace(v.StringValue),
                A2UiValueKind.Array => context.DataModel.GetArrayLength(v.ContainerHandle) > 0,
                A2UiValueKind.Boolean => v.BoolValue,
                A2UiValueKind.Number => double.IsFinite(v.NumberValue),
                A2UiValueKind.Object => true,
                _ => false,
            };

            return A2UiFunctionResult.FromValidation(
                ok ? A2UiValidationResult.Pass : A2UiValidationResult.Fail("REQUIRED", "This field is required."));
        }
    }

    private sealed class RegexFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "regex",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOrAgent,
            RequiresUserActivation: false,
            Description: "Validates a string value against a regular expression with ReDoS protection.",
            ReturnType: "ValidationResult");

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context)
        {
            A2UiFunctionResult valRes = context.EvaluateArg(args, "value");
            if (valRes.HasError)
            {
                return valRes;
            }

            A2UiFunctionResult patRes = context.EvaluateArg(args, "pattern");
            if (patRes.HasError)
            {
                return patRes;
            }

            string pattern = patRes.Value.ToDisplayString();
            if (string.IsNullOrEmpty(pattern))
            {
                return A2UiFunctionResult.FromValidation(A2UiValidationResult.Fail("INVALID_PATTERN", "Regex pattern is required."));
            }

            string input = valRes.Value.ToDisplayString();
            TimeSpan timeout = context.Limits.RegexTimeout;

            try
            {
                bool matched;
                try
                {
                    // Prefer NonBacktracking for linear-time ReDoS immunity.
                    matched = Regex.IsMatch(input, pattern, RegexOptions.NonBacktracking, timeout);
                }
                catch (NotSupportedException)
                {
                    // Patterns using lookarounds/backreferences fall back to bounded-timeout engine.
                    matched = Regex.IsMatch(input, pattern, RegexOptions.None, timeout);
                }

                return A2UiFunctionResult.FromValidation(
                    matched ? A2UiValidationResult.Pass : A2UiValidationResult.Fail("REGEX_MISMATCH", "Value does not match required format."));
            }
            catch (RegexMatchTimeoutException)
            {
                return A2UiFunctionResult.FromValidation(
                    A2UiValidationResult.Fail("REGEX_TIMEOUT", "Validation pattern timed out."));
            }
            catch (ArgumentException)
            {
                return A2UiFunctionResult.FromValidation(
                    A2UiValidationResult.Fail("INVALID_PATTERN", "Invalid regular expression pattern."));
            }
        }
    }

    private sealed class LengthFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "length",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOrAgent,
            RequiresUserActivation: false,
            Description: "Validates string or array length against optional min and max bounds.",
            ReturnType: "ValidationResult");

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context)
        {
            A2UiFunctionResult valRes = context.EvaluateArg(args, "value");
            if (valRes.HasError)
            {
                return valRes;
            }

            int len = valRes.Value.Kind switch
            {
                A2UiValueKind.String => valRes.Value.StringValue?.Length ?? 0,
                A2UiValueKind.Array => context.DataModel.GetArrayLength(valRes.Value.ContainerHandle),
                A2UiValueKind.Null or A2UiValueKind.Undefined => 0,
                _ => valRes.Value.ToDisplayString().Length,
            };

            A2UiFunctionResult minRes = context.EvaluateArg(args, "min");
            if (!minRes.HasError && minRes.Value.TryGetNumber(out double min) && len < min)
            {
                return A2UiFunctionResult.FromValidation(
                    A2UiValidationResult.Fail("LENGTH_MIN", $"Must be at least {min.ToString("G", CultureInfo.InvariantCulture)} items/characters."));
            }

            A2UiFunctionResult maxRes = context.EvaluateArg(args, "max");
            if (!maxRes.HasError && maxRes.Value.TryGetNumber(out double max) && len > max)
            {
                return A2UiFunctionResult.FromValidation(
                    A2UiValidationResult.Fail("LENGTH_MAX", $"Must be at most {max.ToString("G", CultureInfo.InvariantCulture)} items/characters."));
            }

            return A2UiFunctionResult.FromValidation(A2UiValidationResult.Pass);
        }
    }

    private sealed class NumericFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "numeric",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOrAgent,
            RequiresUserActivation: false,
            Description: "Validates that a value is numeric and within optional min/max bounds.",
            ReturnType: "ValidationResult");

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context)
        {
            A2UiFunctionResult valRes = context.EvaluateArg(args, "value");
            if (valRes.HasError)
            {
                return valRes;
            }

            if (!valRes.Value.TryGetNumber(out double num))
            {
                return A2UiFunctionResult.FromValidation(
                    A2UiValidationResult.Fail("NOT_NUMERIC", "Value must be a valid number."));
            }

            A2UiFunctionResult minRes = context.EvaluateArg(args, "min");
            if (!minRes.HasError && minRes.Value.TryGetNumber(out double min) && num < min)
            {
                return A2UiFunctionResult.FromValidation(
                    A2UiValidationResult.Fail("NUMERIC_MIN", $"Value must be at least {min.ToString("G", CultureInfo.InvariantCulture)}."));
            }

            A2UiFunctionResult maxRes = context.EvaluateArg(args, "max");
            if (!maxRes.HasError && maxRes.Value.TryGetNumber(out double max) && num > max)
            {
                return A2UiFunctionResult.FromValidation(
                    A2UiValidationResult.Fail("NUMERIC_MAX", $"Value must be at most {max.ToString("G", CultureInfo.InvariantCulture)}."));
            }

            return A2UiFunctionResult.FromValidation(A2UiValidationResult.Pass);
        }
    }

    private sealed class EmailFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "email",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.RendererOrAgent,
            RequiresUserActivation: false,
            Description: "Validates standard email address syntax without backtracking.",
            ReturnType: "ValidationResult");

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context)
        {
            A2UiFunctionResult valRes = context.EvaluateArg(args, "value");
            if (valRes.HasError)
            {
                return valRes;
            }

            string text = valRes.Value.Kind == A2UiValueKind.String ? (valRes.Value.StringValue ?? string.Empty) : string.Empty;
            bool valid = IsValidEmail(text.AsSpan());
            return A2UiFunctionResult.FromValidation(
                valid ? A2UiValidationResult.Pass : A2UiValidationResult.Fail("INVALID_EMAIL", "Enter a valid email address."));
        }

        private static bool IsValidEmail(ReadOnlySpan<char> s)
        {
            if (s.Length < 5 || s.Length > 254)
            {
                return false;
            }

            int at = s.IndexOf('@');
            if (at <= 0 || at >= s.Length - 3)
            {
                return false;
            }

            ReadOnlySpan<char> local = s.Slice(0, at);
            ReadOnlySpan<char> domain = s.Slice(at + 1);
            if (domain.IndexOf('@') >= 0 || local.Length > 64)
            {
                return false;
            }

            if (local[0] == '.' || local[local.Length - 1] == '.' || local.IndexOf("..") >= 0)
            {
                return false;
            }

            for (int i = 0; i < local.Length; i++)
            {
                char c = local[i];
                if (char.IsWhiteSpace(c) || char.IsControl(c))
                {
                    return false;
                }
            }

            int dot = domain.LastIndexOf('.');
            if (dot <= 0 || dot >= domain.Length - 2 || domain[0] == '.' || domain[0] == '-' || domain.IndexOf("..") >= 0)
            {
                return false;
            }

            for (int i = 0; i < domain.Length; i++)
            {
                char c = domain[i];
                if (!(char.IsAsciiLetterOrDigit(c) || c == '.' || c == '-'))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
