using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace Ravia.Engine.Tests;

/// <summary>
/// Declarations of one Rust source file. <c>rustc</c> checks each layout number that is read here, because the numbers
/// come from <c>assert!(size_of::&lt;T&gt;() == N)</c> and <c>assert!(offset_of!(T, field) == N)</c>. A declaration that
/// cannot be read fails the test and is never skipped.
/// </summary>
internal sealed partial class RustDeclarations
{
    /// <summary>Binary operators of the constants, the loosest first.</summary>
    private static readonly string[] s_operators = ["|", "&", "<<", "*"];

    private readonly string _code;

    internal RustDeclarations(string code) => _code = OtherPointerWidth().Replace(Comment().Replace(code, string.Empty), string.Empty);

    /// <summary>A field. <c>Count</c> is null for a single value, and <c>Type</c> is the element type of an array.</summary>
    internal readonly record struct Field(string Name, string Type, int? Count, int Offset);

    internal static RustDeclarations Read(params ReadOnlySpan<string> repositoryPaths)
    {
        string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(CallerPath())!, "..", ".."));
        string code = string.Empty;
        foreach (string path in repositoryPaths)
        {
            code += File.ReadAllText(Path.Combine(root, path)) + "\n";
        }

        return new RustDeclarations(code);
    }

    internal int SizeOf(string type) =>
        Asserted($@"assert!\(\s*(?:std::mem::)?size_of::<{type}>\(\)\s*==\s*(?<value>[^)]+?)\s*\)", $"size_of {type}");

    /// <summary>Fields of a <c>#[repr(C)]</c> struct in declaration order. Every field needs an offset assertion.</summary>
    internal List<Field> FieldsOf(string type)
    {
        string body = Single($@"#\[repr\(C\)\]\s*(?:#\[[^\]]*\]\s*)*pub struct {type}\s*\{{(?<value>.*?)\n\}}", $"struct {type}").Groups["value"].Value;
        var fields = new List<Field>();
        foreach (Match field in All(FieldDeclaration(), body, type))
        {
            string name = field.Groups["name"].Value;
            int offset = Asserted($@"assert!\(\s*(?:std::mem::)?offset_of!\(\s*{type}\s*,\s*{name}\s*\)\s*==\s*(?<value>[^)]+?)\s*\)", $"offset_of {type}.{name}");
            string fieldType = field.Groups["type"].Value;
            int? count = null;
            while (ArrayType().Match(fieldType) is { Success: true } array)
            {
                count = (count ?? 1) * (int)Value(array.Groups["count"].Value, "usize");
                fieldType = array.Groups["type"].Value;
            }

            fields.Add(new Field(name, fieldType, count, offset));
        }

        Assert.NotEmpty(fields);
        return fields;
    }

    /// <summary>Variants of a <c>#[repr(u32)]</c> enum, by name without underscores in upper case.</summary>
    internal Dictionary<string, ulong> EnumValues(string type)
    {
        string body = Single($@"#\[repr\(u32\)\]\s*(?:#\[[^\]]*\]\s*)*pub enum {type}\s*\{{(?<value>.*?)\n\}}", $"enum {type}").Groups["value"].Value;
        return All(Variant(), body, type).ToDictionary(
            static match => match.Groups["name"].Value.ToUpperInvariant(), match => Value(match.Groups["value"].Value, "u32"));
    }

    /// <summary>Every integer constant with a prefix, by the rest of its name without underscores.</summary>
    internal Dictionary<string, ulong> Constants(string prefix)
    {
        MatchCollection constants = Regex.Matches(_code, $@"^pub const {prefix}(?<name>[A-Z0-9_]+): (?<type>[^=]+?) =\s*(?<value>[^;]+);", RegexOptions.Multiline);
        Assert.True(constants.Count == Regex.Count(_code, $@"\bconst\s+{prefix}"), $"Cannot read every Rust constant {prefix}*");
        return constants.Where(static match => match.Groups["type"].Value is not ("f32" or "f64"))
            .ToDictionary(
                static match => match.Groups["name"].Value.Replace("_", string.Empty, StringComparison.Ordinal),
                match => Value(match.Groups["value"].Value, match.Groups["type"].Value));
    }

    /// <summary>The only match in the source.</summary>
    private Match Single(string pattern, string what)
    {
        MatchCollection matches = Regex.Matches(_code, pattern, RegexOptions.Singleline | RegexOptions.Multiline);
        Assert.True(matches.Count == 1, $"The Rust source has {matches.Count} declarations of {what}");
        return matches[0];
    }

    /// <summary>The number of an assertion. Several assertions of the same number must agree. <c>word</c> is the size of a pointer.</summary>
    private int Asserted(string pattern, string what)
    {
        List<ulong> values = [.. Regex.Matches(_code, pattern)
            .Select(match => Value(Word().Replace(match.Groups["value"].Value, nint.Size.ToString(CultureInfo.InvariantCulture)), "usize")).Distinct()];
        Assert.True(values.Count == 1, $"The Rust source asserts {values.Count} values for {what}");
        return (int)values[0];
    }

    /// <summary>Every declaration in a body. Only attributes may remain.</summary>
    private static MatchCollection All(Regex declaration, string body, string type)
    {
        body = Attribute().Replace(body, string.Empty);
        string rest = declaration.Replace(body, string.Empty);
        Assert.True(string.IsNullOrWhiteSpace(rest), $"Cannot read this part of {type}: {rest.Trim()}");
        return declaration.Matches(body);
    }

    /// <summary>The value of a constant expression of an unsigned type. The test fails if it cannot be read.</summary>
    internal ulong Value(string text, string type)
    {
        var tokens = new Queue<string>(Token().Matches(text).Select(static match => match.Value));

        // The type of a complement is only known without casts.
        Assert.False(tokens.Contains("!") && tokens.Contains("as"), $"Cannot read the Rust expression '{text}'");
        ulong value = Operation(tokens, 0, AllBits(type));
        Assert.True(tokens.Count == 0, $"Cannot read the Rust expression '{text}'");
        return value;
    }

    private ulong Operation(Queue<string> tokens, int level, ulong allBits)
    {
        if (level == s_operators.Length)
        {
            return Operand(tokens, allBits);
        }

        ulong left = Operation(tokens, level + 1, allBits);
        while (tokens.TryPeek(out string? next) && next == s_operators[level])
        {
            tokens.Dequeue();
            ulong right = Operation(tokens, level + 1, allBits);
            left = allBits & (next switch
            {
                "|" => left | right,
                "&" => left & right,
                "<<" => left << checked((int)right),
                _ => checked(left * right),
            });
        }

        return left;
    }

    private ulong Operand(Queue<string> tokens, ulong allBits)
    {
        Assert.True(tokens.TryDequeue(out string? token), "A Rust expression ends too early");
        if (token == "!")
        {
            return ~Operand(tokens, allBits) & allBits;
        }

        ulong value;
        if (token == "(")
        {
            value = Operation(tokens, 0, allBits);
            Assert.True(tokens.TryDequeue(out string? close) && close == ")", "A Rust expression has no closing parenthesis");
        }
        else if (ConstantName().IsMatch(token))
        {
            Match constant = Single($@"^pub const {token}: (?<type>\w+) =\s*(?<value>[^;]+);", $"constant {token}");
            value = Value(constant.Groups["value"].Value, constant.Groups["type"].Value);
        }
        else
        {
            value = Literal(token);
        }

        while (tokens.TryPeek(out string? next) && next == "as")
        {
            tokens.Dequeue();
            value &= AllBits(tokens.Dequeue());
        }

        return value;
    }

    private static ulong Literal(string token)
    {
        string digits = token.Replace("_", string.Empty, StringComparison.Ordinal);
        (string number, NumberStyles style) = digits.Length > 2 && digits[1] is 'x' ? (digits[2..], NumberStyles.HexNumber)
            : digits.Length > 2 && digits[1] is 'b' ? (digits[2..], NumberStyles.BinaryNumber) : (digits, NumberStyles.None);
        Assert.True(ulong.TryParse(number, style, CultureInfo.InvariantCulture, out ulong value), $"Cannot read '{token}' in a Rust expression");
        return value;
    }

    private static ulong AllBits(string type)
    {
        int bits = type switch { "u8" => 8, "u16" => 16, "u32" => 32, "u64" => 64, "usize" => nint.Size * 8, _ => 0 };
        Assert.True(bits > 0, $"Cannot read a Rust constant of type {type}");
        return ulong.MaxValue >> (64 - bits);
    }

    private static string CallerPath([CallerFilePath] string path = "") => path;

    [GeneratedRegex("^[A-Z][A-Z0-9_]*$")]
    private static partial Regex ConstantName();

    [GeneratedRegex(@"//[^\n]*|/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    /// <summary>Assertions for the pointer width that this process does not have.</summary>
    private static Regex OtherPointerWidth() => nint.Size == 8 ? Only32Bit() : Only64Bit();

    [GeneratedRegex(@"^#\[cfg\(target_pointer_width = ""32""\)\]\s*const _: \(\) = \{.*?^\};", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex Only32Bit();

    [GeneratedRegex(@"^#\[cfg\(target_pointer_width = ""64""\)\]\s*const _: \(\) = \{.*?^\};", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex Only64Bit();

    [GeneratedRegex(@"\bword\b")]
    private static partial Regex Word();

    [GeneratedRegex(@"#\[[^\]]*\]")]
    private static partial Regex Attribute();

    [GeneratedRegex(@"^\s*(?:pub(?:\(\w+\))? )?(?<name>\w+): (?<type>[^\n]+),\s*$", RegexOptions.Multiline)]
    private static partial Regex FieldDeclaration();

    [GeneratedRegex(@"^\s*(?<name>\w+)(?:\s*=\s*)?(?<value>[^,]*),", RegexOptions.Multiline)]
    private static partial Regex Variant();

    [GeneratedRegex(@"^\[(?<type>.+); (?<count>[^;\]]+)\]$")]
    private static partial Regex ArrayType();

    [GeneratedRegex(@"<<|\w+|\S")]
    private static partial Regex Token();
}
