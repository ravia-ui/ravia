using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Localization;

internal static partial class LocalizationCatalogParser
{
    private static readonly Dictionary<string, string> ArbFormatAliases = new(StringComparer.Ordinal)
    {
        ["decimalPattern"] = "N0",
        ["currency"] = "C",
        ["percentPattern"] = "P0",
        ["yMd"] = "d",
        ["yMMMd"] = "D",
        ["Hm"] = "t",
        ["Hms"] = "T",
    };

    private static readonly Dictionary<string, string> IcuNumberStyles = new(StringComparer.Ordinal)
    {
        ["integer"] = "N0",
        ["decimal"] = "N",
        ["percent"] = "P0",
        ["currency"] = "C",
    };

    private static readonly Dictionary<string, string> IcuDateStyles = new(StringComparer.Ordinal)
    {
        ["short"] = "d",
        ["medium"] = "D",
        ["long"] = "D",
        ["full"] = "D",
    };

    private static readonly Dictionary<string, string> IcuTimeStyles = new(StringComparer.Ordinal)
    {
        ["short"] = "t",
        ["medium"] = "T",
        ["long"] = "T",
        ["full"] = "T",
    };

    private sealed class AstUsageInfo
    {
        public bool UsedInPlural;
        public bool UsedInSelect;
        public bool UsedAsNumber;
        public bool UsedAsDate;
        public bool UsedAsTime;
        public readonly List<(IcuPlaceholderFormatKind Kind, string? Format)> Formats = new();
    }

    private static List<ResolvedPlaceholderModel> ResolveTemplatePlaceholders(
        RawLocaleMessage tmplMsg,
        EquatableArray<IcuNode> ast,
        string filePath,
        List<LocalizationDiagnosticInfo> diagnostics)
    {
        var astOrder = new List<string>();
        var astUsages = new Dictionary<string, AstUsageInfo>(StringComparer.Ordinal);
        CollectAstPlaceholderUsages(ast, astOrder, astUsages);

        // Canonical parameter order: @key.placeholders order first, then any undeclared AST placeholders in first-appearance order.
        var orderedNames = new List<string>();
        var metaByName = new Dictionary<string, PlaceholderMetadataModel>(StringComparer.Ordinal);
        for (int i = 0; i < tmplMsg.Placeholders.Count; i++)
        {
            PlaceholderMetadataModel meta = tmplMsg.Placeholders[i];
            if (!IsValidPlaceholderIdentifier(meta.Name))
            {
                diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV040",
                    filePath,
                    meta.Span,
                    meta.Name,
                    $"placeholder metadata key '{meta.Name}' for '{tmplMsg.Key}' is not a valid C# identifier"));
                continue;
            }

            if (!metaByName.ContainsKey(meta.Name))
            {
                metaByName[meta.Name] = meta;
                orderedNames.Add(meta.Name);
            }
        }

        for (int i = 0; i < astOrder.Count; i++)
        {
            if (!metaByName.ContainsKey(astOrder[i]))
            {
                orderedNames.Add(astOrder[i]);
            }
        }

        var result = new List<ResolvedPlaceholderModel>(orderedNames.Count);
        for (int i = 0; i < orderedNames.Count; i++)
        {
            string name = orderedNames[i];
            metaByName.TryGetValue(name, out PlaceholderMetadataModel? meta);
            astUsages.TryGetValue(name, out AstUsageInfo? usage);

            PlaceholderTypeKind typeKind;
            if (meta?.DeclaredType is not null)
            {
                if (!TryMapDeclaredType(meta.DeclaredType, out typeKind))
                {
                    diagnostics.Add(new LocalizationDiagnosticInfo(
                        "RAV045",
                        filePath,
                        meta.Span,
                        name,
                        $"unsupported placeholder type '{meta.DeclaredType}' (supported: String, int, long, double, num, float, decimal, bool, DateTime, DateTimeOffset, DateOnly, TimeOnly, Guid)"));
                    typeKind = PlaceholderTypeKind.String;
                }
            }
            else if (usage is not null && usage.UsedInPlural)
            {
                typeKind = PlaceholderTypeKind.Int32;
            }
            else if (usage is not null && usage.UsedInSelect)
            {
                typeKind = PlaceholderTypeKind.String;
            }
            else if (usage is not null && usage.UsedAsNumber)
            {
                typeKind = PlaceholderTypeKind.Double;
            }
            else if (usage is not null && (usage.UsedAsDate || usage.UsedAsTime))
            {
                typeKind = PlaceholderTypeKind.DateTime;
            }
            else
            {
                typeKind = PlaceholderTypeKind.String;
            }

            // Validate usage compatibility on template itself.
            if (usage is not null)
            {
                if (usage.UsedInPlural && !IsNumericType(typeKind))
                {
                    diagnostics.Add(new LocalizationDiagnosticInfo(
                        "RAV042",
                        filePath,
                        meta?.Span ?? tmplMsg.ValueSpan,
                        name,
                        $"plural/selectordinal placeholder '{name}' requires a numeric type (int, long, double, float, or decimal), not '{GetCSharpTypeName(typeKind)}'"));
                }

                if (usage.UsedInSelect && typeKind != PlaceholderTypeKind.String)
                {
                    diagnostics.Add(new LocalizationDiagnosticInfo(
                        "RAV042",
                        filePath,
                        meta?.Span ?? tmplMsg.ValueSpan,
                        name,
                        $"select placeholder '{name}' requires type 'string', not '{GetCSharpTypeName(typeKind)}'"));
                }
            }

            string? defaultFormat = null;
            if (meta?.DeclaredFormat is not null)
            {
                if (TryResolveFormatSpec(
                        typeKind,
                        IcuPlaceholderFormatKind.InlineDotNet,
                        meta.DeclaredFormat,
                        allowArbAlias: true,
                        out string? resolvedFmt,
                        out string? fmtError))
                {
                    defaultFormat = resolvedFmt;
                }
                else
                {
                    diagnostics.Add(new LocalizationDiagnosticInfo(
                        "RAV045",
                        filePath,
                        meta.Span,
                        name,
                        fmtError!));
                }
            }

            if (usage is not null)
            {
                for (int f = 0; f < usage.Formats.Count; f++)
                {
                    (IcuPlaceholderFormatKind kind, string? rawSpec) = usage.Formats[f];
                    if (kind == IcuPlaceholderFormatKind.None)
                    {
                        continue;
                    }

                    if (!TryResolveFormatSpec(typeKind, kind, rawSpec, allowArbAlias: false, out _, out string? fmtError))
                    {
                        diagnostics.Add(new LocalizationDiagnosticInfo(
                            "RAV045",
                            filePath,
                            tmplMsg.ValueSpan,
                            name,
                            fmtError!));
                    }
                }
            }

            result.Add(new ResolvedPlaceholderModel(
                name,
                EscapeCSharpIdentifier(name),
                typeKind,
                GetCSharpTypeName(typeKind),
                defaultFormat));
        }

        return result;
    }

    private static bool ValidateTranslatedAst(
        RawLocaleMessage trMsg,
        Dictionary<string, ResolvedPlaceholderModel> templateParams,
        string filePath,
        List<LocalizationDiagnosticInfo> diagnostics)
    {
        var order = new List<string>();
        var usages = new Dictionary<string, AstUsageInfo>(StringComparer.Ordinal);
        CollectAstPlaceholderUsages(trMsg.Ast, order, usages);

        bool valid = true;
        for (int i = 0; i < order.Count; i++)
        {
            string name = order[i];
            if (!templateParams.TryGetValue(name, out ResolvedPlaceholderModel? tmplParam) || tmplParam is null)
            {
                diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV042",
                    filePath,
                    trMsg.ValueSpan,
                    trMsg.Key,
                    $"translated placeholder '{{{name}}}' is not declared in the template locale"));
                valid = false;
                continue;
            }

            AstUsageInfo usage = usages[name];
            if (usage.UsedInPlural && !IsNumericType(tmplParam.TypeKind))
            {
                diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV042",
                    filePath,
                    trMsg.ValueSpan,
                    trMsg.Key,
                    $"placeholder '{name}' is used in plural/selectordinal, incompatible with template type '{tmplParam.CSharpTypeName}'"));
                valid = false;
            }

            if (usage.UsedInSelect && tmplParam.TypeKind != PlaceholderTypeKind.String)
            {
                diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV042",
                    filePath,
                    trMsg.ValueSpan,
                    trMsg.Key,
                    $"placeholder '{name}' is used in select, incompatible with template type '{tmplParam.CSharpTypeName}'"));
                valid = false;
            }

            if (usage.UsedAsNumber && !IsNumericType(tmplParam.TypeKind))
            {
                diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV042",
                    filePath,
                    trMsg.ValueSpan,
                    trMsg.Key,
                    $"placeholder '{name}' uses ICU 'number' format, incompatible with template type '{tmplParam.CSharpTypeName}'"));
                valid = false;
            }

            if ((usage.UsedAsDate || usage.UsedAsTime) && !IsDateOrTimeType(tmplParam.TypeKind))
            {
                diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV042",
                    filePath,
                    trMsg.ValueSpan,
                    trMsg.Key,
                    $"placeholder '{name}' uses ICU date/time format, incompatible with template type '{tmplParam.CSharpTypeName}'"));
                valid = false;
            }

            for (int f = 0; f < usage.Formats.Count; f++)
            {
                (IcuPlaceholderFormatKind kind, string? rawSpec) = usage.Formats[f];
                if (kind == IcuPlaceholderFormatKind.None)
                {
                    continue;
                }

                if (!TryResolveFormatSpec(tmplParam.TypeKind, kind, rawSpec, allowArbAlias: false, out _, out string? fmtError))
                {
                    diagnostics.Add(new LocalizationDiagnosticInfo(
                        "RAV045",
                        filePath,
                        trMsg.ValueSpan,
                        name,
                        fmtError!));
                    valid = false;
                }
            }
        }

        if (!ValidatePluralInt32Bounds(trMsg.Ast, templateParams, filePath, trMsg.Key, trMsg.ValueSpan, diagnostics))
        {
            valid = false;
        }

        return valid;
    }

    private static bool ValidatePluralInt32Bounds(
        EquatableArray<IcuNode> nodes,
        Dictionary<string, ResolvedPlaceholderModel> paramMap,
        string filePath,
        string key,
        SourceSpan valueSpan,
        List<LocalizationDiagnosticInfo> diagnostics)
    {
        bool valid = true;
        for (int i = 0; i < nodes.Length; i++)
        {
            switch (nodes[i])
            {
                case IcuPluralNode plural:
                    if (paramMap.TryGetValue(plural.VariableName, out ResolvedPlaceholderModel? p) &&
                        p is not null &&
                        p.TypeKind == PlaceholderTypeKind.Int32)
                    {
                        if (plural.Offset < int.MinValue || plural.Offset > int.MaxValue)
                        {
                            diagnostics.Add(new LocalizationDiagnosticInfo(
                                "RAV043",
                                filePath,
                                valueSpan,
                                key,
                                $"plural offset '{plural.Offset}' exceeds 32-bit int range for placeholder '{plural.VariableName}'"));
                            valid = false;
                        }

                        for (int b = 0; b < plural.Branches.Length; b++)
                        {
                            IcuPluralBranch br = plural.Branches[b];
                            if (br.IsExactMatch && (br.ExactValue < int.MinValue || br.ExactValue > int.MaxValue))
                            {
                                diagnostics.Add(new LocalizationDiagnosticInfo(
                                    "RAV043",
                                    filePath,
                                    valueSpan,
                                    key,
                                    $"plural exact selector '={br.ExactValue}' exceeds 32-bit int range for placeholder '{plural.VariableName}'"));
                                valid = false;
                            }

                            if (!ValidatePluralInt32Bounds(br.Body, paramMap, filePath, key, valueSpan, diagnostics))
                            {
                                valid = false;
                            }
                        }
                    }
                    else
                    {
                        for (int b = 0; b < plural.Branches.Length; b++)
                        {
                            if (!ValidatePluralInt32Bounds(plural.Branches[b].Body, paramMap, filePath, key, valueSpan, diagnostics))
                            {
                                valid = false;
                            }
                        }
                    }

                    break;

                case IcuSelectNode sel:
                    for (int b = 0; b < sel.Branches.Length; b++)
                    {
                        if (!ValidatePluralInt32Bounds(sel.Branches[b].Body, paramMap, filePath, key, valueSpan, diagnostics))
                        {
                            valid = false;
                        }
                    }

                    break;
            }
        }

        return valid;
    }

    private static void CollectAstPlaceholderUsages(
        EquatableArray<IcuNode> nodes,
        List<string> order,
        Dictionary<string, AstUsageInfo> usages)
    {
        for (int i = 0; i < nodes.Length; i++)
        {
            switch (nodes[i])
            {
                case IcuPlaceholderNode ph:
                    {
                        AstUsageInfo info = GetOrAddUsage(ph.Name, order, usages);
                        if (ph.FormatKind == IcuPlaceholderFormatKind.Number) info.UsedAsNumber = true;
                        else if (ph.FormatKind == IcuPlaceholderFormatKind.Date) info.UsedAsDate = true;
                        else if (ph.FormatKind == IcuPlaceholderFormatKind.Time) info.UsedAsTime = true;
                        if (ph.FormatKind != IcuPlaceholderFormatKind.None)
                        {
                            info.Formats.Add((ph.FormatKind, ph.FormatSpec));
                        }

                        break;
                    }

                case IcuPluralNode plural:
                    {
                        AstUsageInfo info = GetOrAddUsage(plural.VariableName, order, usages);
                        info.UsedInPlural = true;
                        for (int b = 0; b < plural.Branches.Length; b++)
                        {
                            CollectAstPlaceholderUsages(plural.Branches[b].Body, order, usages);
                        }

                        break;
                    }

                case IcuSelectNode sel:
                    {
                        AstUsageInfo info = GetOrAddUsage(sel.VariableName, order, usages);
                        info.UsedInSelect = true;
                        for (int b = 0; b < sel.Branches.Length; b++)
                        {
                            CollectAstPlaceholderUsages(sel.Branches[b].Body, order, usages);
                        }

                        break;
                    }
            }
        }
    }

    private static AstUsageInfo GetOrAddUsage(
        string name,
        List<string> order,
        Dictionary<string, AstUsageInfo> usages)
    {
        if (!usages.TryGetValue(name, out AstUsageInfo? info) || info is null)
        {
            info = new AstUsageInfo();
            usages[name] = info;
            order.Add(name);
        }

        return info;
    }

    internal static bool TryResolveFormatSpec(
        PlaceholderTypeKind typeKind,
        IcuPlaceholderFormatKind kind,
        string? rawSpec,
        bool allowArbAlias,
        out string? resolvedDotNetFormat,
        out string? error)
    {
        resolvedDotNetFormat = null;
        error = null;

        if (kind == IcuPlaceholderFormatKind.None && string.IsNullOrEmpty(rawSpec))
        {
            return true;
        }

        if (typeKind is PlaceholderTypeKind.String or PlaceholderTypeKind.Boolean or PlaceholderTypeKind.Guid)
        {
            error = $"format specifier '{rawSpec ?? kind.ToString()}' is not supported on placeholder type '{GetCSharpTypeName(typeKind)}'";
            return false;
        }

        if (kind == IcuPlaceholderFormatKind.Number)
        {
            if (!IsNumericType(typeKind))
            {
                error = $"ICU 'number' format is not compatible with type '{GetCSharpTypeName(typeKind)}'";
                return false;
            }

            if (string.IsNullOrEmpty(rawSpec))
            {
                resolvedDotNetFormat = "N";
                return true;
            }

            if (IcuNumberStyles.TryGetValue(rawSpec!, out string? mapped) && mapped is not null)
            {
                resolvedDotNetFormat = mapped;
                return true;
            }

            error = $"unsupported ICU number style '{rawSpec}' (supported: integer, decimal, percent, currency)";
            return false;
        }

        if (kind == IcuPlaceholderFormatKind.Date)
        {
            if (typeKind is not (PlaceholderTypeKind.DateTime or PlaceholderTypeKind.DateTimeOffset or PlaceholderTypeKind.DateOnly))
            {
                error = $"ICU 'date' format is not compatible with type '{GetCSharpTypeName(typeKind)}'";
                return false;
            }

            if (string.IsNullOrEmpty(rawSpec))
            {
                resolvedDotNetFormat = "d";
                return true;
            }

            if (IcuDateStyles.TryGetValue(rawSpec!, out string? mapped) && mapped is not null)
            {
                resolvedDotNetFormat = mapped;
                return true;
            }

            error = $"unsupported ICU date style '{rawSpec}' (supported: short, medium, long, full)";
            return false;
        }

        if (kind == IcuPlaceholderFormatKind.Time)
        {
            if (typeKind is not (PlaceholderTypeKind.DateTime or PlaceholderTypeKind.DateTimeOffset or PlaceholderTypeKind.TimeOnly))
            {
                error = $"ICU 'time' format is not compatible with type '{GetCSharpTypeName(typeKind)}'";
                return false;
            }

            if (string.IsNullOrEmpty(rawSpec))
            {
                resolvedDotNetFormat = "t";
                return true;
            }

            if (IcuTimeStyles.TryGetValue(rawSpec!, out string? mapped) && mapped is not null)
            {
                resolvedDotNetFormat = mapped;
                return true;
            }

            error = $"unsupported ICU time style '{rawSpec}' (supported: short, medium, long, full)";
            return false;
        }

        // Inline .NET :fmt or ARB @key.placeholders.<name>.format
        string spec = rawSpec?.Trim() ?? string.Empty;
        if (spec.Length == 0)
        {
            error = "format specifier cannot be empty";
            return false;
        }

        if (allowArbAlias && ArbFormatAliases.TryGetValue(spec, out string? aliasMapped) && aliasMapped is not null)
        {
            spec = aliasMapped;
        }

        if (!HasBalancedQuotes(spec))
        {
            error = $"format specifier '{rawSpec}' has unbalanced quotes";
            return false;
        }

        if (IsNumericType(typeKind))
        {
            if (IsValidNumericFormat(typeKind, spec))
            {
                resolvedDotNetFormat = spec;
                return true;
            }

            error = $"unsupported numeric format specifier '{rawSpec}' for type '{GetCSharpTypeName(typeKind)}'";
            return false;
        }

        if (IsDateOrTimeType(typeKind))
        {
            if (IsValidDateTimeFormat(typeKind, spec))
            {
                resolvedDotNetFormat = spec;
                return true;
            }

            error = $"unsupported date/time format specifier '{rawSpec}' for type '{GetCSharpTypeName(typeKind)}'";
            return false;
        }

        error = $"format specifier '{rawSpec}' is not supported on type '{GetCSharpTypeName(typeKind)}'";
        return false;
    }

    private static bool IsValidNumericFormat(PlaceholderTypeKind typeKind, string spec)
    {
        // Standard numeric format: single letter + optional 0..99 precision.
        if (spec.Length <= 3 && char.IsLetter(spec[0]))
        {
            bool digitsOnly = true;
            for (int i = 1; i < spec.Length; i++)
            {
                if (spec[i] < '0' || spec[i] > '9')
                {
                    digitsOnly = false;
                    break;
                }
            }

            if (digitsOnly)
            {
                char f = char.ToUpperInvariant(spec[0]);
                if (f is 'C' or 'E' or 'F' or 'G' or 'N' or 'P')
                {
                    return true;
                }

                if (f is 'D' or 'X')
                {
                    return typeKind is PlaceholderTypeKind.Int32 or PlaceholderTypeKind.Int64;
                }

                if (f == 'R')
                {
                    // Pass-2 guardrail: round-trip [Rr] is valid only on float/double (rejected on int/long/decimal in .NET).
                    return typeKind is PlaceholderTypeKind.Single or PlaceholderTypeKind.Double;
                }

                return false;
            }
        }

        // Custom numeric format: must contain at least one '#' or '0' outside quotes and no unquoted letters except E/e.
        bool hasDigitToken = false;
        char quote = '\0';
        for (int i = 0; i < spec.Length; i++)
        {
            char c = spec[i];
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                continue;
            }

            if (c == '\\' && i + 1 < spec.Length)
            {
                i++;
                continue;
            }

            if (c == '\'' || c == '"')
            {
                quote = c;
                continue;
            }

            if (c == '0' || c == '#')
            {
                hasDigitToken = true;
            }
            else if (char.IsLetter(c) && c != 'E' && c != 'e')
            {
                return false;
            }
        }

        return hasDigitToken;
    }

    private static bool IsValidDateTimeFormat(PlaceholderTypeKind typeKind, string spec)
    {
        if (spec.Length == 1)
        {
            char c = spec[0];
            return typeKind switch
            {
                PlaceholderTypeKind.DateTime =>
                    c is 'd' or 'D' or 'f' or 'F' or 'g' or 'G' or 'm' or 'M' or 'o' or 'O' or 'r' or 'R' or 's' or 't' or 'T' or 'u' or 'U' or 'y' or 'Y',
                PlaceholderTypeKind.DateTimeOffset =>
                    c is 'd' or 'D' or 'f' or 'F' or 'g' or 'G' or 'm' or 'M' or 'o' or 'O' or 'r' or 'R' or 's' or 't' or 'T' or 'u' or 'y' or 'Y',
                PlaceholderTypeKind.DateOnly =>
                    c is 'd' or 'D' or 'm' or 'M' or 'o' or 'O' or 'r' or 'R' or 'y' or 'Y',
                PlaceholderTypeKind.TimeOnly =>
                    c is 't' or 'T' or 'o' or 'O' or 'r' or 'R',
                _ => false,
            };
        }

        bool allowDateTokens = typeKind != PlaceholderTypeKind.TimeOnly;
        bool allowTimeTokens = typeKind != PlaceholderTypeKind.DateOnly;
        bool hasValidToken = false;
        char quote = '\0';

        for (int i = 0; i < spec.Length; i++)
        {
            char c = spec[i];
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                continue;
            }

            if (c == '\\' && i + 1 < spec.Length)
            {
                i++;
                continue;
            }

            if (c == '\'' || c == '"')
            {
                quote = c;
                continue;
            }

            if (c is 'y' or 'M' or 'd' or 'g')
            {
                if (!allowDateTokens) return false;
                hasValidToken = true;
            }
            else if (c is 'H' or 'h' or 'm' or 's' or 'f' or 'F' or 't' or 'K' or 'z')
            {
                if (!allowTimeTokens) return false;
                hasValidToken = true;
            }
            else if (char.IsLetter(c))
            {
                // Reject unsupported Flutter intl-only skeletons like "ABBR_MONTH_DAY", "yMMMMEEEEd", "compact".
                return false;
            }
        }

        return hasValidToken;
    }

    private static bool HasBalancedQuotes(string s)
    {
        char quote = '\0';
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (quote == '\0' && c == '\\' && i + 1 < s.Length)
            {
                i++;
                continue;
            }

            if (quote == '\0' && (c == '\'' || c == '"'))
            {
                quote = c;
            }
            else if (quote != '\0' && c == quote)
            {
                quote = '\0';
            }
        }

        return quote == '\0';
    }

    private static bool TryMapDeclaredType(string rawType, out PlaceholderTypeKind kind)
    {
        switch (rawType.Trim().ToLowerInvariant())
        {
            case "string": kind = PlaceholderTypeKind.String; return true;
            case "int": kind = PlaceholderTypeKind.Int32; return true;
            case "long": kind = PlaceholderTypeKind.Int64; return true;
            case "double":
            case "num": kind = PlaceholderTypeKind.Double; return true;
            case "float": kind = PlaceholderTypeKind.Single; return true;
            case "decimal": kind = PlaceholderTypeKind.Decimal; return true;
            case "bool": kind = PlaceholderTypeKind.Boolean; return true;
            case "datetime": kind = PlaceholderTypeKind.DateTime; return true;
            case "datetimeoffset": kind = PlaceholderTypeKind.DateTimeOffset; return true;
            case "dateonly": kind = PlaceholderTypeKind.DateOnly; return true;
            case "timeonly": kind = PlaceholderTypeKind.TimeOnly; return true;
            case "guid": kind = PlaceholderTypeKind.Guid; return true;
            default: kind = PlaceholderTypeKind.String; return false;
        }
    }

    internal static bool IsNumericType(PlaceholderTypeKind kind) =>
        kind is PlaceholderTypeKind.Int32 or PlaceholderTypeKind.Int64 or PlaceholderTypeKind.Double or PlaceholderTypeKind.Single or PlaceholderTypeKind.Decimal;

    private static bool IsDateOrTimeType(PlaceholderTypeKind kind) =>
        kind is PlaceholderTypeKind.DateTime or PlaceholderTypeKind.DateTimeOffset or PlaceholderTypeKind.DateOnly or PlaceholderTypeKind.TimeOnly;

    private static string GetCSharpTypeName(PlaceholderTypeKind kind) => kind switch
    {
        PlaceholderTypeKind.String => "string",
        PlaceholderTypeKind.Int32 => "int",
        PlaceholderTypeKind.Int64 => "long",
        PlaceholderTypeKind.Double => "double",
        PlaceholderTypeKind.Single => "float",
        PlaceholderTypeKind.Decimal => "decimal",
        PlaceholderTypeKind.Boolean => "bool",
        PlaceholderTypeKind.DateTime => "global::System.DateTime",
        PlaceholderTypeKind.DateTimeOffset => "global::System.DateTimeOffset",
        PlaceholderTypeKind.DateOnly => "global::System.DateOnly",
        PlaceholderTypeKind.TimeOnly => "global::System.TimeOnly",
        PlaceholderTypeKind.Guid => "global::System.Guid",
        _ => "string",
    };
}
