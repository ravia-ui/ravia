using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Styling;

internal readonly struct CustomThemeColorEntry : IEquatable<CustomThemeColorEntry>
{
    public readonly string TokenName;
    public readonly ushort SlotIndex;
    public readonly bool IsBuiltInOverride;
    public readonly string? BuiltInEnumMember;
    public readonly uint LightRgba8;
    public readonly uint DarkRgba8;
    public readonly bool HasExplicitLight;
    public readonly bool HasExplicitDark;

    public CustomThemeColorEntry(
        string tokenName,
        ushort slotIndex,
        bool isBuiltInOverride,
        string? builtInEnumMember,
        uint lightRgba8,
        uint darkRgba8,
        bool hasExplicitLight = true,
        bool hasExplicitDark = true)
    {
        TokenName = tokenName;
        SlotIndex = slotIndex;
        IsBuiltInOverride = isBuiltInOverride;
        BuiltInEnumMember = builtInEnumMember;
        LightRgba8 = lightRgba8;
        DarkRgba8 = darkRgba8;
        HasExplicitLight = hasExplicitLight;
        HasExplicitDark = hasExplicitDark;
    }

    public bool Equals(CustomThemeColorEntry other) =>
        string.Equals(TokenName, other.TokenName, StringComparison.Ordinal) &&
        SlotIndex == other.SlotIndex &&
        IsBuiltInOverride == other.IsBuiltInOverride &&
        string.Equals(BuiltInEnumMember, other.BuiltInEnumMember, StringComparison.Ordinal) &&
        LightRgba8 == other.LightRgba8 &&
        DarkRgba8 == other.DarkRgba8 &&
        HasExplicitLight == other.HasExplicitLight &&
        HasExplicitDark == other.HasExplicitDark;

    public override bool Equals(object? obj) => obj is CustomThemeColorEntry other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(TokenName);
            h = (h * 397) ^ SlotIndex;
            h = (h * 397) ^ (IsBuiltInOverride ? 1 : 0);
            h = (h * 397) ^ (BuiltInEnumMember is null ? 0 : StringComparer.Ordinal.GetHashCode(BuiltInEnumMember));
            h = (h * 397) ^ (int)LightRgba8;
            h = (h * 397) ^ (int)DarkRgba8;
            h = (h * 397) ^ (HasExplicitLight ? 1 : 0);
            h = (h * 397) ^ (HasExplicitDark ? 1 : 0);
            return h;
        }
    }
}

internal readonly struct RawNonColorTokenSnapshot : IEquatable<RawNonColorTokenSnapshot>
{
    public readonly string FullCssName;
    public readonly ThemeTokenKind Kind;
    public readonly string TokenName;
    public readonly string RawValue;
    public readonly string SourcePath;
    public readonly SourceSpan Span;

    public RawNonColorTokenSnapshot(
        string fullCssName,
        ThemeTokenKind kind,
        string tokenName,
        string rawValue,
        string sourcePath,
        SourceSpan span)
    {
        FullCssName = fullCssName;
        Kind = kind;
        TokenName = tokenName;
        RawValue = rawValue;
        SourcePath = sourcePath;
        Span = span;
    }

    public bool Equals(RawNonColorTokenSnapshot other) =>
        Kind == other.Kind &&
        string.Equals(FullCssName, other.FullCssName, StringComparison.Ordinal) &&
        string.Equals(TokenName, other.TokenName, StringComparison.Ordinal) &&
        string.Equals(RawValue, other.RawValue, StringComparison.Ordinal) &&
        string.Equals(SourcePath, other.SourcePath, StringComparison.Ordinal) &&
        Span.Equals(other.Span);

    public override bool Equals(object? obj) => obj is RawNonColorTokenSnapshot other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = (int)Kind;
            h = (h * 397) ^ (FullCssName is null ? 0 : StringComparer.Ordinal.GetHashCode(FullCssName));
            h = (h * 397) ^ (TokenName is null ? 0 : StringComparer.Ordinal.GetHashCode(TokenName));
            h = (h * 397) ^ (RawValue is null ? 0 : StringComparer.Ordinal.GetHashCode(RawValue));
            h = (h * 397) ^ (SourcePath is null ? 0 : StringComparer.Ordinal.GetHashCode(SourcePath));
            h = (h * 397) ^ Span.GetHashCode();
            return h;
        }
    }
}

internal readonly struct CustomThemeTokenEntry : IEquatable<CustomThemeTokenEntry>
{
    public readonly ThemeTokenKind Kind;
    public readonly string TokenName;
    public readonly float ValuePx;

    public CustomThemeTokenEntry(ThemeTokenKind kind, string tokenName, float valuePx)
    {
        Kind = kind;
        TokenName = tokenName;
        ValuePx = valuePx == 0f ? 0f : valuePx;
    }

    public bool Equals(CustomThemeTokenEntry other) =>
        Kind == other.Kind &&
        string.Equals(TokenName, other.TokenName, StringComparison.Ordinal) &&
        BitConverter.DoubleToInt64Bits(ValuePx) == BitConverter.DoubleToInt64Bits(other.ValuePx);

    public override bool Equals(object? obj) => obj is CustomThemeTokenEntry other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = (int)Kind;
            h = (h * 397) ^ (TokenName is null ? 0 : StringComparer.Ordinal.GetHashCode(TokenName));
            h = (h * 397) ^ ValuePx.GetHashCode();
            return h;
        }
    }
}

internal readonly struct CustomThemeDiagnostic : IEquatable<CustomThemeDiagnostic>
{
    public readonly string FilePath;
    public readonly string Subject;
    public readonly string Message;
    public readonly string DiagnosticId;
    public readonly SourceSpan Span;

    public CustomThemeDiagnostic(
        string filePath,
        string subject,
        string message,
        string diagnosticId = "RAV034",
        SourceSpan? span = null)
    {
        FilePath = filePath;
        Subject = subject;
        Message = message;
        DiagnosticId = string.IsNullOrEmpty(diagnosticId) ? "RAV034" : diagnosticId;
        Span = span ?? new SourceSpan(0, 1, 1, 1);
    }

    public bool Equals(CustomThemeDiagnostic other) =>
        string.Equals(FilePath, other.FilePath, StringComparison.Ordinal) &&
        string.Equals(Subject, other.Subject, StringComparison.Ordinal) &&
        string.Equals(Message, other.Message, StringComparison.Ordinal) &&
        string.Equals(DiagnosticId, other.DiagnosticId, StringComparison.Ordinal) &&
        Span.Equals(other.Span);

    public override bool Equals(object? obj) => obj is CustomThemeDiagnostic other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = FilePath is null ? 0 : StringComparer.Ordinal.GetHashCode(FilePath);
            h = (h * 397) ^ (Subject is null ? 0 : StringComparer.Ordinal.GetHashCode(Subject));
            h = (h * 397) ^ (Message is null ? 0 : StringComparer.Ordinal.GetHashCode(Message));
            h = (h * 397) ^ (DiagnosticId is null ? 0 : StringComparer.Ordinal.GetHashCode(DiagnosticId));
            h = (h * 397) ^ Span.GetHashCode();
            return h;
        }
    }
}

internal readonly struct CustomThemeModel : IEquatable<CustomThemeModel>
{
    public const ushort FirstCustomSlot = 24;
    public const ushort MaxSlotExclusive = 64;
    public const int MaxCustomColors = MaxSlotExclusive - FirstCustomSlot; // 40 slots (24..63)

    public static CustomThemeModel Empty => default;

    public readonly EquatableArray<CustomThemeColorEntry> Colors;
    public readonly EquatableArray<CustomThemeTokenEntry> NonColorTokens;
    public readonly EquatableArray<RawNonColorTokenSnapshot> RawNonColorTokens;
    public readonly EquatableArray<CustomThemeDiagnostic> Diagnostics;

    public CustomThemeModel(
        EquatableArray<CustomThemeColorEntry> colors,
        EquatableArray<CustomThemeDiagnostic> diagnostics,
        EquatableArray<CustomThemeTokenEntry> nonColorTokens = default,
        EquatableArray<RawNonColorTokenSnapshot> rawNonColorTokens = default)
    {
        Colors = colors;
        NonColorTokens = nonColorTokens;
        RawNonColorTokens = rawNonColorTokens;
        Diagnostics = diagnostics;
    }

    public bool IsEmpty => Colors.IsEmpty && NonColorTokens.IsEmpty && RawNonColorTokens.IsEmpty && Diagnostics.IsEmpty;

    public bool HasColors => !Colors.IsEmpty;

    public bool HasNonColorTokens => !NonColorTokens.IsEmpty;

    public CustomThemeModel WithoutDiagnostics() =>
        Diagnostics.IsEmpty ? this : new CustomThemeModel(Colors, EquatableArray<CustomThemeDiagnostic>.Empty, NonColorTokens, RawNonColorTokens);

    public bool TryGetColor(string tokenName, out CustomThemeColorEntry entry)
    {
        for (int i = 0; i < Colors.Length; i++)
        {
            if (string.Equals(Colors[i].TokenName, tokenName, StringComparison.Ordinal))
            {
                entry = Colors[i];
                return true;
            }
        }

        entry = default;
        return false;
    }

    public bool TryGetNonColorToken(ThemeTokenKind kind, string tokenName, out CustomThemeTokenEntry entry)
    {
        for (int i = 0; i < NonColorTokens.Length; i++)
        {
            if (NonColorTokens[i].Kind == kind &&
                string.Equals(NonColorTokens[i].TokenName, tokenName, StringComparison.Ordinal))
            {
                entry = NonColorTokens[i];
                return true;
            }
        }

        entry = default;
        return false;
    }

    public bool TryGetCustomColor(string tokenName, out CustomThemeColorEntry entry)
    {
        for (int i = 0; i < Colors.Length; i++)
        {
            if (!Colors[i].IsBuiltInOverride &&
                string.Equals(Colors[i].TokenName, tokenName, StringComparison.Ordinal))
            {
                entry = Colors[i];
                return true;
            }
        }

        entry = default;
        return false;
    }

    public bool Equals(CustomThemeModel other) =>
        Colors.Equals(other.Colors) &&
        NonColorTokens.Equals(other.NonColorTokens) &&
        RawNonColorTokens.Equals(other.RawNonColorTokens) &&
        Diagnostics.Equals(other.Diagnostics);

    public override bool Equals(object? obj) => obj is CustomThemeModel other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = Colors.GetHashCode();
            h = (h * 397) ^ NonColorTokens.GetHashCode();
            h = (h * 397) ^ RawNonColorTokens.GetHashCode();
            h = (h * 397) ^ Diagnostics.GetHashCode();
            return h;
        }
    }
}

internal readonly record struct EmittedThemeColorMember(
    CustomThemeColorEntry Entry,
    string PropertyName,
    string SlotConstName);

internal static class RaviaThemeTokensEmitter
{
    public const string HintName = "RaviaThemeTokens.g.cs";

    public static string? Emit(string? rootNamespace, CustomThemeModel model)
    {
        if ((!model.HasColors && !model.HasNonColorTokens) || !model.Diagnostics.IsEmpty)
        {
            return null;
        }

        string ns = string.IsNullOrWhiteSpace(rootNamespace) ? "Ravia.Generated" : rootNamespace!.Trim();
        var sb = new StringBuilder(1024);
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        if (model.HasColors)
        {
            sb.Append("[assembly: global::Ravia.RaviaThemeTokensAttribute(typeof(global::")
                .Append(ns)
                .AppendLine(".RaviaThemeTokens))]");
            sb.AppendLine();
        }

        sb.Append("namespace ").Append(ns).AppendLine(";");
        sb.AppendLine();
        sb.AppendLine("/// <summary>");
        sb.AppendLine("/// Compile-time custom theme palettes and <see cref=\"global::Ravia.ColorToken\"/> constants generated from");
        sb.AppendLine("/// <c>ravia.theme.json</c> / <c>ravia.theme.css</c> (app-level GPU uniform palette slots <c>24..63</c>).");
        sb.AppendLine("/// </summary>");
        sb.AppendLine("public static partial class RaviaThemeTokens");
        sb.AppendLine("{");

        if (model.HasColors)
        {
            List<EmittedThemeColorMember> allocated = AllocateColorMembers(model);
            for (int i = 0; i < allocated.Count; i++)
            {
                EmittedThemeColorMember member = allocated[i];
                CustomThemeColorEntry entry = member.Entry;
                string propName = member.PropertyName;
                string slotConst = member.SlotConstName;
                sb.Append("    /// <summary>GPU <see cref=\"global::Ravia.ThemePalette\"/> slot index (<c>")
                    .Append(entry.SlotIndex.ToString(CultureInfo.InvariantCulture))
                    .Append("</c>) for custom theme token <c>")
                    .Append(entry.TokenName)
                    .AppendLine("</c>.</summary>");
                sb.Append("    public const ushort ").Append(slotConst).Append(" = ")
                    .Append(entry.SlotIndex.ToString(CultureInfo.InvariantCulture)).AppendLine(";");
                sb.AppendLine();

                sb.Append("    /// <summary>O(1) theme-swappable <see cref=\"global::Ravia.ColorToken\"/> for custom token <c>")
                    .Append(entry.TokenName)
                    .Append("</c> (Light <c>#").Append(entry.LightRgba8.ToString("X8", CultureInfo.InvariantCulture))
                    .Append("</c>, Dark <c>#").Append(entry.DarkRgba8.ToString("X8", CultureInfo.InvariantCulture))
                    .AppendLine("</c>).</summary>");
                sb.Append("    public static global::Ravia.ColorToken ").Append(propName)
                    .Append(" => global::Ravia.ColorToken.FromThemeSlot(").Append(slotConst).AppendLine(");");
                sb.AppendLine();
            }

            sb.AppendLine("    /// <summary>Pre-populated Light <see cref=\"global::Ravia.ThemePalette\"/> including all custom and overridden theme colors.</summary>");
            sb.AppendLine("    public static global::Ravia.ThemePalette Light => CreateLight();");
            sb.AppendLine();
            sb.AppendLine("    /// <summary>Pre-populated Dark <see cref=\"global::Ravia.ThemePalette\"/> including all custom and overridden theme colors.</summary>");
            sb.AppendLine("    public static global::Ravia.ThemePalette Dark => CreateDark();");
            sb.AppendLine();

            EmitPaletteFactory(sb, "CreateLight", "ThemePalettes.Light", isDark: false, model);
            sb.AppendLine();
            EmitPaletteFactory(sb, "CreateDark", "ThemePalettes.Dark", isDark: true, model);
        }

        if (model.HasNonColorTokens)
        {
            if (model.HasColors)
            {
                sb.AppendLine();
            }

            Emission.ComponentStyleEmitter.EmitNonColorTokenGroupClasses(sb, model.NonColorTokens, "    ");
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    private static void EmitPaletteFactory(
        StringBuilder sb,
        string methodName,
        string basePaletteExpr,
        bool isDark,
        CustomThemeModel model)
    {
        sb.Append("    /// <summary>Creates a fresh ").Append(isDark ? "Dark" : "Light")
            .AppendLine(" <see cref=\"global::Ravia.ThemePalette\"/> populated with custom theme colors.</summary>");
        sb.Append("    public static global::Ravia.ThemePalette ").Append(methodName).AppendLine("()");
        sb.AppendLine("    {");
        sb.Append("        global::Ravia.ThemePalette palette = global::Ravia.").Append(basePaletteExpr).AppendLine(";");
        for (int i = 0; i < model.Colors.Length; i++)
        {
            CustomThemeColorEntry entry = model.Colors[i];
            uint rgba = isDark ? entry.DarkRgba8 : entry.LightRgba8;
            if (entry.IsBuiltInOverride && entry.BuiltInEnumMember is not null)
            {
                sb.Append("        palette.SetColor(global::Ravia.ThemeColorId.")
                    .Append(entry.BuiltInEnumMember)
                    .Append(", global::Ravia.ThemeColorRgba.FromHexRgba(0x")
                    .Append(rgba.ToString("X8", CultureInfo.InvariantCulture))
                    .AppendLine("u));");
            }
            else
            {
                sb.Append("        palette.SetColor(")
                    .Append(entry.SlotIndex.ToString(CultureInfo.InvariantCulture))
                    .Append(", global::Ravia.ThemeColorRgba.FromHexRgba(0x")
                    .Append(rgba.ToString("X8", CultureInfo.InvariantCulture))
                    .AppendLine("u));");
            }
        }

        sb.AppendLine("        return palette;");
        sb.AppendLine("    }");
    }

    internal static List<EmittedThemeColorMember> AllocateColorMembers(CustomThemeModel model)
    {
        var customEntries = new List<CustomThemeColorEntry>(model.Colors.Length);
        for (int i = 0; i < model.Colors.Length; i++)
        {
            if (!model.Colors[i].IsBuiltInOverride)
            {
                customEntries.Add(model.Colors[i]);
            }
        }

        if (customEntries.Count == 0)
        {
            return new List<EmittedThemeColorMember>(0);
        }

        HashSet<string> usedNames = CreateReservedMemberNameSet(model.HasNonColorTokens);
        string[] assignedProps = new string[customEntries.Count];

        // Allocate non-*Slot candidates before *Slot-suffixed candidates so `--color-brand`
        // keeps `Brand` + `BrandSlot` while `--color-brand-slot` deterministically disambiguates
        // to `BrandSlot2` + `BrandSlot2Slot` regardless of declaration order.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < customEntries.Count; i++)
            {
                string candidate = ToPascalCandidate(customEntries[i].TokenName);
                bool endsWithSlot = candidate.EndsWith("Slot", StringComparison.Ordinal);
                if ((pass == 0) == endsWithSlot)
                {
                    continue;
                }

                string unique = candidate;
                int suffix = 2;
                while (usedNames.Contains(unique) || usedNames.Contains(unique + "Slot"))
                {
                    unique = candidate + suffix.ToString(CultureInfo.InvariantCulture);
                    suffix++;
                }

                usedNames.Add(unique);
                usedNames.Add(unique + "Slot");
                assignedProps[i] = unique;
            }
        }

        var result = new List<EmittedThemeColorMember>(customEntries.Count);
        for (int i = 0; i < customEntries.Count; i++)
        {
            string propName = assignedProps[i];
            result.Add(new EmittedThemeColorMember(customEntries[i], propName, propName + "Slot"));
        }

        return result;
    }

    internal static bool HasColorMemberCollision(
        CustomThemeModel model,
        string oldTokenName,
        string newTokenName,
        out string? collidingMember)
    {
        collidingMember = null;
        string newProp = ToPascalCandidate(newTokenName);
        string newSlot = newProp + "Slot";

        HashSet<string> occupied = CreateReservedMemberNameSet(model.HasNonColorTokens);
        List<EmittedThemeColorMember> existing = AllocateColorMembers(model);
        for (int i = 0; i < existing.Count; i++)
        {
            if (string.Equals(existing[i].Entry.TokenName, oldTokenName, StringComparison.Ordinal))
            {
                continue;
            }

            occupied.Add(existing[i].PropertyName);
            occupied.Add(existing[i].SlotConstName);
        }

        if (occupied.Contains(newProp))
        {
            collidingMember = newProp;
            return true;
        }

        if (occupied.Contains(newSlot))
        {
            collidingMember = newSlot;
            return true;
        }

        return false;
    }

    private static HashSet<string> CreateReservedMemberNameSet(bool hasNonColorTokens)
    {
        var usedNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "RaviaThemeTokens",
            "Light",
            "Dark",
            "CreateLight",
            "CreateDark",
            "Equals",
            "ReferenceEquals",
            "GetHashCode",
            "GetType",
            "ToString",
        };
        if (hasNonColorTokens)
        {
            usedNames.Add("Spacing");
            usedNames.Add("Radius");
            usedNames.Add("FontSize");
        }

        return usedNames;
    }

    internal static string ToPascalCandidate(string tokenName)
    {
        var sb = new StringBuilder(tokenName.Length);
        bool upperNext = true;
        for (int i = 0; i < tokenName.Length; i++)
        {
            char c = tokenName[i];
            if (c == '-' || c == '_')
            {
                upperNext = true;
                continue;
            }

            sb.Append(upperNext ? char.ToUpperInvariant(c) : c);
            upperNext = false;
        }

        string candidate = sb.Length > 0 ? sb.ToString() : "CustomColor";
        if (char.IsDigit(candidate[0]))
        {
            candidate = "Color" + candidate;
        }

        return candidate;
    }
}
