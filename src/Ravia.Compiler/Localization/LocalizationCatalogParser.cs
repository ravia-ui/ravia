using System.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Localization;

internal static partial class LocalizationCatalogParser
{
    private static readonly HashSet<string> ReservedMemberNames = new(StringComparer.Ordinal)
    {
        "CurrentCulture",
        "CultureEpoch",
        "DefaultCulture",
        "ObserverCount",
        "SetCulture",
        "Subscribe",
        "Unsubscribe",
        "TryGetString",
        "TryGetUtf8",
        "WarmAllCultures",
        "For",
        "View",
        "GetString",
        "GetUtf8",
        "GetCulture",
        "ResolveActiveLocaleIndex",
        "TryGetStaticString",
        "TryGetStaticUtf8",
        "ToString",
        "Equals",
        "GetHashCode",
        "GetType",
        "ReferenceEquals",
        "MemberwiseClone",
        "Finalize",
    };

    private sealed class RawLocaleMessage
    {
        public readonly string Key;
        public readonly SourceSpan KeySpan;
        public readonly string RawText;
        public readonly SourceSpan ValueSpan;
        public string? Description;
        public readonly List<PlaceholderMetadataModel> Placeholders = new();
        public EquatableArray<IcuNode> Ast;
        public bool HasValidAst;

        public RawLocaleMessage(string key, SourceSpan keySpan, string rawText, SourceSpan valueSpan)
        {
            Key = key;
            KeySpan = keySpan;
            RawText = rawText;
            ValueSpan = valueSpan;
        }
    }

    private sealed class ParsedFileModel
    {
        public readonly string FilePath;
        public readonly string Locale;
        public readonly string ClassName;
        public readonly string Namespace;
        public readonly bool IsExplicitTemplate;
        public readonly List<RawLocaleMessage> Messages;
        public readonly Dictionary<string, RawLocaleMessage> MessagesByKey;

        public ParsedFileModel(
            string filePath,
            string locale,
            string className,
            string @namespace,
            bool isExplicitTemplate,
            List<RawLocaleMessage> messages,
            Dictionary<string, RawLocaleMessage> messagesByKey)
        {
            FilePath = filePath;
            Locale = locale;
            ClassName = className;
            Namespace = @namespace;
            IsExplicitTemplate = isExplicitTemplate;
            Messages = messages;
            MessagesByKey = messagesByKey;
        }
    }

    public static bool IsLocalizationFile(string path) =>
        path.EndsWith(".arb", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".ravia.l10n.json", StringComparison.OrdinalIgnoreCase);

    public static LocalizationParseResult Parse(
        EquatableArray<LocalizationSourceFile> files,
        LocalizationGlobalOptions globalOptions)
    {
        if (files.IsEmpty)
        {
            return LocalizationParseResult.Empty;
        }

        var diagnostics = new List<LocalizationDiagnosticInfo>();
        var orderedFiles = new List<LocalizationSourceFile>(files.Length);
        for (int i = 0; i < files.Length; i++)
        {
            orderedFiles.Add(files[i]);
        }

        orderedFiles.Sort(static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));

        var parsedFiles = new List<ParsedFileModel>(orderedFiles.Count);
        for (int i = 0; i < orderedFiles.Count; i++)
        {
            ParsedFileModel? parsed = ParseSingleFile(orderedFiles[i], globalOptions, diagnostics);
            if (parsed is not null)
            {
                parsedFiles.Add(parsed);
            }
        }

        if (parsedFiles.Count == 0)
        {
            return new LocalizationParseResult(
                EquatableArray<ResolvedLocalizationCatalog>.Empty,
                EquatableArray<LocalizationDiagnosticInfo>.FromList(diagnostics));
        }

        // Group files by (Namespace, ClassName).
        var groups = new Dictionary<string, List<ParsedFileModel>>(StringComparer.Ordinal);
        var groupKeys = new List<string>();
        for (int i = 0; i < parsedFiles.Count; i++)
        {
            ParsedFileModel f = parsedFiles[i];
            string groupKey = f.Namespace + "|" + f.ClassName;
            if (!groups.TryGetValue(groupKey, out List<ParsedFileModel>? list) || list is null)
            {
                list = new List<ParsedFileModel>();
                groups[groupKey] = list;
                groupKeys.Add(groupKey);
            }

            list.Add(f);
        }

        groupKeys.Sort(StringComparer.Ordinal);

        var catalogs = new List<ResolvedLocalizationCatalog>(groupKeys.Count);
        var seenHintNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int g = 0; g < groupKeys.Count; g++)
        {
            List<ParsedFileModel> group = groups[groupKeys[g]];
            ResolvedLocalizationCatalog? catalog = BuildCatalog(group, globalOptions, diagnostics);
            if (catalog is not null)
            {
                if (!seenHintNames.Add(catalog.HintName))
                {
                    diagnostics.Add(new LocalizationDiagnosticInfo(
                        "RAV044",
                        catalog.TemplateFilePath,
                        new SourceSpan(0, 1, 1, 1),
                        catalog.FullTypeName,
                        $"duplicate localization catalog '{catalog.FullTypeName}' (colliding HintName '{catalog.HintName}')"));
                    continue;
                }

                catalogs.Add(catalog);
            }
        }

        return new LocalizationParseResult(
            EquatableArray<ResolvedLocalizationCatalog>.FromList(catalogs),
            EquatableArray<LocalizationDiagnosticInfo>.FromList(diagnostics));
    }

    private static ParsedFileModel? ParseSingleFile(
        LocalizationSourceFile file,
        LocalizationGlobalOptions globalOptions,
        List<LocalizationDiagnosticInfo> diagnostics)
    {
        if (!L10nJsonReader.TryParseRootObject(file.Path, file.Content, diagnostics, out L10nJsonValue? root) ||
            root?.Properties is null)
        {
            return null;
        }

        bool isRaviaJson = file.Path.EndsWith(".ravia.l10n.json", StringComparison.OrdinalIgnoreCase);
        bool hasMessagesObj = isRaviaJson && root.TryGetProperty("messages", out L10nJsonProperty? messagesProp) &&
                              messagesProp is not null;

        string? fileLocale = null;
        string? fileClassName = null;
        string? fileNamespace = null;
        bool isTemplateFromFile = false;

        if (hasMessagesObj)
        {
            if (root.TryGetProperty("locale", out L10nJsonProperty? lp) && lp?.Value.Kind == L10nJsonKind.String)
            {
                fileLocale = lp.Value.StringValue;
            }
            else if (root.TryGetProperty("@@locale", out L10nJsonProperty? alp) && alp?.Value.Kind == L10nJsonKind.String)
            {
                fileLocale = alp.Value.StringValue;
            }

            if (root.TryGetProperty("className", out L10nJsonProperty? cp) && cp?.Value.Kind == L10nJsonKind.String)
            {
                fileClassName = cp.Value.StringValue;
            }

            if (root.TryGetProperty("namespace", out L10nJsonProperty? np) && np?.Value.Kind == L10nJsonKind.String)
            {
                fileNamespace = np.Value.StringValue;
            }

            if (root.TryGetProperty("isTemplate", out L10nJsonProperty? tp) && tp?.Value.Kind == L10nJsonKind.Boolean)
            {
                isTemplateFromFile = string.Equals(tp.Value.StringValue, "true", StringComparison.Ordinal);
            }
        }
        else
        {
            if (root.TryGetProperty("@@locale", out L10nJsonProperty? alp) && alp?.Value.Kind == L10nJsonKind.String)
            {
                fileLocale = alp.Value.StringValue;
            }

            if (root.TryGetProperty("@@x-class", out L10nJsonProperty? acp) && acp?.Value.Kind == L10nJsonKind.String)
            {
                fileClassName = acp.Value.StringValue;
            }

            if (root.TryGetProperty("@@x-namespace", out L10nJsonProperty? anp) && anp?.Value.Kind == L10nJsonKind.String)
            {
                fileNamespace = anp.Value.StringValue;
            }
        }

        string? rawLocale = file.Options.Locale ?? fileLocale ?? InferLocaleFromFileName(file.Path);
        if (string.IsNullOrWhiteSpace(rawLocale) || !TryNormalizeBcp47(rawLocale!, out string normalizedLocale))
        {
            diagnostics.Add(new LocalizationDiagnosticInfo(
                "RAV040",
                file.Path,
                root.Span,
                Path.GetFileName(file.Path),
                string.IsNullOrWhiteSpace(rawLocale)
                    ? "missing BCP-47 locale tag (specify '@@locale'/'locale', <RaviaLocalization Locale=\"...\" />, or filename suffix such as 'app_en.arb')"
                    : $"invalid BCP-47 locale tag '{rawLocale}'"));
            return null;
        }

        string className = file.Options.ClassName ?? fileClassName ?? globalOptions.ClassName ?? "AppStrings";
        if (!IsValidCSharpTypeIdentifier(className))
        {
            diagnostics.Add(new LocalizationDiagnosticInfo(
                "RAV040",
                file.Path,
                root.Span,
                className,
                $"invalid localization catalog class name '{className}'"));
            return null;
        }

        string ns = file.Options.Namespace ?? fileNamespace ?? globalOptions.Namespace ?? globalOptions.RootNamespace ?? "Ravia.Localization";
        if (!string.IsNullOrEmpty(ns) && !IsValidCSharpNamespace(ns))
        {
            diagnostics.Add(new LocalizationDiagnosticInfo(
                "RAV040",
                file.Path,
                root.Span,
                ns,
                $"invalid localization catalog namespace '{ns}'"));
            return null;
        }

        var messages = new List<RawLocaleMessage>();
        var messagesByKey = new Dictionary<string, RawLocaleMessage>(StringComparer.Ordinal);
        var orphanMetadata = new List<(string TargetKey, SourceSpan Span, L10nJsonValue MetaObj)>();

        if (hasMessagesObj)
        {
            _ = root.TryGetProperty("messages", out L10nJsonProperty? mp);
            if (mp is null || mp.Value.Kind != L10nJsonKind.Object || mp.Value.Properties is null)
            {
                diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV040",
                    file.Path,
                    mp?.Value.Span ?? root.Span,
                    "messages",
                    "'messages' property must be a JSON object"));
                return null;
            }

            for (int i = 0; i < mp.Value.Properties.Count; i++)
            {
                L10nJsonProperty entry = mp.Value.Properties[i];
                if (entry.Value.Kind == L10nJsonKind.String)
                {
                    var rawMsg = new RawLocaleMessage(entry.Name, entry.NameSpan, entry.Value.StringValue ?? string.Empty, entry.Value.Span);
                    messages.Add(rawMsg);
                    messagesByKey[entry.Name] = rawMsg;
                }
                else if (entry.Value.Kind == L10nJsonKind.Object)
                {
                    if (!entry.Value.TryGetProperty("text", out L10nJsonProperty? textProp) ||
                        textProp is null ||
                        textProp.Value.Kind != L10nJsonKind.String)
                    {
                        diagnostics.Add(new LocalizationDiagnosticInfo(
                            "RAV040",
                            file.Path,
                            entry.Value.Span,
                            entry.Name,
                            $"message object '{entry.Name}' must define a string 'text' property"));
                        continue;
                    }

                    var rawMsg = new RawLocaleMessage(entry.Name, entry.NameSpan, textProp.Value.StringValue ?? string.Empty, textProp.Value.Span);
                    PopulateMetadata(rawMsg, entry.Value, file.Path, diagnostics);
                    messages.Add(rawMsg);
                    messagesByKey[entry.Name] = rawMsg;
                }
                else
                {
                    diagnostics.Add(new LocalizationDiagnosticInfo(
                        "RAV040",
                        file.Path,
                        entry.Value.Span,
                        entry.Name,
                        $"message '{entry.Name}' must be a JSON string or message object"));
                }
            }
        }
        else
        {
            for (int i = 0; i < root.Properties.Count; i++)
            {
                L10nJsonProperty prop = root.Properties[i];
                if (prop.Name.StartsWith("@@", StringComparison.Ordinal))
                {
                    // Ignore all file-level ARB metadata keys (@@locale, @@last_modified, @@author, @@context, @@x-*).
                    continue;
                }

                if (prop.Name.StartsWith("@", StringComparison.Ordinal))
                {
                    string targetKey = prop.Name.Substring(1);
                    if (prop.Value.Kind != L10nJsonKind.Object)
                    {
                        diagnostics.Add(new LocalizationDiagnosticInfo(
                            "RAV040",
                            file.Path,
                            prop.Value.Span,
                            prop.Name,
                            $"ARB metadata entry '{prop.Name}' must be a JSON object"));
                        continue;
                    }

                    orphanMetadata.Add((targetKey, prop.NameSpan, prop.Value));
                    continue;
                }

                if (prop.Value.Kind != L10nJsonKind.String)
                {
                    diagnostics.Add(new LocalizationDiagnosticInfo(
                        "RAV040",
                        file.Path,
                        prop.Value.Span,
                        prop.Name,
                        $"ARB message '{prop.Name}' must have a JSON string value"));
                    continue;
                }

                var rawMsg = new RawLocaleMessage(prop.Name, prop.NameSpan, prop.Value.StringValue ?? string.Empty, prop.Value.Span);
                messages.Add(rawMsg);
                messagesByKey[prop.Name] = rawMsg;
            }

            for (int i = 0; i < orphanMetadata.Count; i++)
            {
                (string targetKey, SourceSpan metaSpan, L10nJsonValue metaObj) = orphanMetadata[i];
                if (!messagesByKey.TryGetValue(targetKey, out RawLocaleMessage? targetMsg) || targetMsg is null)
                {
                    diagnostics.Add(new LocalizationDiagnosticInfo(
                        "RAV040",
                        file.Path,
                        metaSpan,
                        "@" + targetKey,
                        $"orphan ARB metadata '@{targetKey}' has no matching message key '{targetKey}' in '{Path.GetFileName(file.Path)}'"));
                    continue;
                }

                PopulateMetadata(targetMsg, metaObj, file.Path, diagnostics);
            }
        }

        // Parse ICU MessageFormat AST for every message in this file.
        for (int i = 0; i < messages.Count; i++)
        {
            RawLocaleMessage msg = messages[i];
            msg.HasValidAst = IcuMessageParser.TryParse(
                msg.RawText,
                file.Path,
                msg.Key,
                msg.ValueSpan,
                diagnostics,
                out EquatableArray<IcuNode> ast);
            msg.Ast = ast;
        }

        return new ParsedFileModel(
            file.Path,
            normalizedLocale,
            className,
            ns,
            file.Options.IsTemplate || isTemplateFromFile,
            messages,
            messagesByKey);
    }

    private static void PopulateMetadata(
        RawLocaleMessage msg,
        L10nJsonValue metaObj,
        string filePath,
        List<LocalizationDiagnosticInfo> diagnostics)
    {
        if (metaObj.TryGetProperty("description", out L10nJsonProperty? descProp) &&
            descProp is not null &&
            descProp.Value.Kind == L10nJsonKind.String)
        {
            msg.Description = descProp.Value.StringValue;
        }

        if (!metaObj.TryGetProperty("placeholders", out L10nJsonProperty? phProp) || phProp is null)
        {
            return;
        }

        if (phProp.Value.Kind != L10nJsonKind.Object || phProp.Value.Properties is null)
        {
            diagnostics.Add(new LocalizationDiagnosticInfo(
                "RAV040",
                filePath,
                phProp.Value.Span,
                msg.Key,
                $"'placeholders' metadata for '{msg.Key}' must be a JSON object"));
            return;
        }

        for (int i = 0; i < phProp.Value.Properties.Count; i++)
        {
            L10nJsonProperty p = phProp.Value.Properties[i];
            if (p.Value.Kind != L10nJsonKind.Object)
            {
                diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV040",
                    filePath,
                    p.Value.Span,
                    p.Name,
                    $"placeholder metadata '{p.Name}' for '{msg.Key}' must be a JSON object"));
                continue;
            }

            string? declaredType = null;
            string? declaredFormat = null;
            if (p.Value.TryGetProperty("type", out L10nJsonProperty? tp) && tp is not null)
            {
                if (tp.Value.Kind == L10nJsonKind.String)
                {
                    declaredType = tp.Value.StringValue;
                }
                else
                {
                    diagnostics.Add(new LocalizationDiagnosticInfo(
                        "RAV045",
                        filePath,
                        tp.Value.Span,
                        p.Name,
                        $"placeholder '{p.Name}' 'type' must be a string"));
                }
            }

            if (p.Value.TryGetProperty("format", out L10nJsonProperty? fp) && fp is not null)
            {
                if (fp.Value.Kind == L10nJsonKind.String)
                {
                    declaredFormat = fp.Value.StringValue;
                }
                else
                {
                    diagnostics.Add(new LocalizationDiagnosticInfo(
                        "RAV045",
                        filePath,
                        fp.Value.Span,
                        p.Name,
                        $"placeholder '{p.Name}' 'format' must be a string"));
                }
            }

            msg.Placeholders.Add(new PlaceholderMetadataModel(p.Name, declaredType, declaredFormat, p.NameSpan));
        }
    }

    private static ResolvedLocalizationCatalog? BuildCatalog(
        List<ParsedFileModel> group,
        LocalizationGlobalOptions globalOptions,
        List<LocalizationDiagnosticInfo> diagnostics)
    {
        // Detect duplicate locales within the same catalog.
        var deduped = new List<ParsedFileModel>(group.Count);
        var seenLocales = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < group.Count; i++)
        {
            ParsedFileModel f = group[i];
            if (!seenLocales.Add(f.Locale))
            {
                diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV044",
                    f.FilePath,
                    new SourceSpan(0, 1, 1, 1),
                    f.Locale,
                    $"duplicate locale '{f.Locale}' in localization catalog '{f.ClassName}'"));
                continue;
            }

            deduped.Add(f);
        }

        if (deduped.Count == 0)
        {
            return null;
        }

        // Select template locale: explicit IsTemplate -> matches DefaultLocale -> "en" / "en-*" -> first sorted.
        ParsedFileModel templateFile = SelectTemplateFile(deduped, globalOptions.DefaultLocale);

        // Order supported locales with template at index 0, remaining sorted deterministically.
        var orderedLocales = new List<ParsedFileModel>(deduped.Count) { templateFile };
        var nonTemplate = new List<ParsedFileModel>(deduped.Count - 1);
        for (int i = 0; i < deduped.Count; i++)
        {
            if (!ReferenceEquals(deduped[i], templateFile))
            {
                nonTemplate.Add(deduped[i]);
            }
        }

        nonTemplate.Sort(static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Locale, b.Locale));
        orderedLocales.AddRange(nonTemplate);

        var supportedLocaleTags = new List<string>(orderedLocales.Count);
        var localeIndexByTag = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < orderedLocales.Count; i++)
        {
            supportedLocaleTags.Add(orderedLocales[i].Locale);
            localeIndexByTag[orderedLocales[i].Locale] = i;
        }

        // Resolve all template messages in deterministic order.
        var resolvedMessages = new List<ResolvedMessageEntry>(templateFile.Messages.Count);
        var usedMemberNames = new Dictionary<string, string>(StringComparer.Ordinal);
        int nextMessageId = 0;

        for (int m = 0; m < templateFile.Messages.Count; m++)
        {
            RawLocaleMessage tmplMsg = templateFile.Messages[m];
            if (!TryNormalizeMemberName(tmplMsg.Key, out string memberName))
            {
                diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV040",
                    templateFile.FilePath,
                    tmplMsg.KeySpan,
                    tmplMsg.Key,
                    $"message key '{tmplMsg.Key}' cannot be normalized to a valid C# identifier (must not be empty, start with a digit, or contain non-identifier characters)"));
                continue;
            }

            if (string.Equals(memberName, templateFile.ClassName, StringComparison.Ordinal) ||
                ReservedMemberNames.Contains(memberName))
            {
                diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV044",
                    templateFile.FilePath,
                    tmplMsg.KeySpan,
                    tmplMsg.Key,
                    $"message key '{tmplMsg.Key}' normalizes to '{memberName}', which collides with '{templateFile.ClassName}' or base class member '{memberName}'"));
                continue;
            }

            if (usedMemberNames.TryGetValue(memberName, out string? previousKey) && previousKey is not null)
            {
                diagnostics.Add(new LocalizationDiagnosticInfo(
                    "RAV044",
                    templateFile.FilePath,
                    tmplMsg.KeySpan,
                    tmplMsg.Key,
                    $"message key '{tmplMsg.Key}' normalizes to '{memberName}', colliding with key '{previousKey}'"));
                continue;
            }

            usedMemberNames[memberName] = tmplMsg.Key;

            EquatableArray<IcuNode> templateAst = tmplMsg.HasValidAst
                ? tmplMsg.Ast
                : EquatableArray<IcuNode>.FromList(new List<IcuNode> { new IcuLiteralNode(tmplMsg.RawText) });

            List<ResolvedPlaceholderModel> resolvedParams = ResolveTemplatePlaceholders(
                tmplMsg,
                templateAst,
                templateFile.FilePath,
                diagnostics);

            var paramMap = new Dictionary<string, ResolvedPlaceholderModel>(StringComparer.Ordinal);
            for (int p = 0; p < resolvedParams.Count; p++)
            {
                paramMap[resolvedParams[p].Name] = resolvedParams[p];
            }

            if (resolvedParams.Count >= 5)
            {
                string textTypeName = memberName + "Text";
                if (string.Equals(textTypeName, templateFile.ClassName, StringComparison.Ordinal) ||
                    ReservedMemberNames.Contains(textTypeName) ||
                    usedMemberNames.ContainsKey(textTypeName))
                {
                    diagnostics.Add(new LocalizationDiagnosticInfo(
                        "RAV044",
                        templateFile.FilePath,
                        tmplMsg.KeySpan,
                        tmplMsg.Key,
                        $"5+ argument message '{tmplMsg.Key}' generates nested type '{textTypeName}', which collides with an existing member or reserved name"));
                    continue;
                }

                usedMemberNames[textTypeName] = tmplMsg.Key;
            }

            if (!ValidatePluralInt32Bounds(templateAst, paramMap, templateFile.FilePath, tmplMsg.Key, tmplMsg.ValueSpan, diagnostics))
            {
                templateAst = EquatableArray<IcuNode>.FromList(new List<IcuNode> { new IcuLiteralNode(tmplMsg.RawText) });
            }

            var localeBodies = new List<ResolvedLocaleMessageBody>(orderedLocales.Count)
            {
                new ResolvedLocaleMessageBody(0, tmplMsg.RawText, templateAst),
            };

            for (int l = 1; l < orderedLocales.Count; l++)
            {
                ParsedFileModel locFile = orderedLocales[l];
                if (locFile.MessagesByKey.TryGetValue(tmplMsg.Key, out RawLocaleMessage? trMsg) && trMsg is not null)
                {
                    if (trMsg.HasValidAst &&
                        ValidateTranslatedAst(trMsg, paramMap, locFile.FilePath, diagnostics))
                    {
                        localeBodies.Add(new ResolvedLocaleMessageBody(l, trMsg.RawText, trMsg.Ast));
                    }
                    else
                    {
                        // Fall back to parent/template AST so the generated catalog always compiles cleanly (no cascading CS0246).
                        ResolvedLocaleMessageBody fallback = ResolveParentFallback(
                            locFile.Locale,
                            tmplMsg.Key,
                            orderedLocales,
                            localeIndexByTag,
                            localeBodies);
                        localeBodies.Add(new ResolvedLocaleMessageBody(l, fallback.RawText, fallback.Ast));
                    }
                }
                else
                {
                    diagnostics.Add(new LocalizationDiagnosticInfo(
                        "RAV041",
                        locFile.FilePath,
                        new SourceSpan(0, 1, 1, 1),
                        tmplMsg.Key,
                        locFile.Locale));

                    ResolvedLocaleMessageBody fallback = ResolveParentFallback(
                        locFile.Locale,
                        tmplMsg.Key,
                        orderedLocales,
                        localeIndexByTag,
                        localeBodies);
                    localeBodies.Add(new ResolvedLocaleMessageBody(l, fallback.RawText, fallback.Ast));
                }
            }

            resolvedMessages.Add(new ResolvedMessageEntry(
                nextMessageId++,
                tmplMsg.Key,
                memberName,
                tmplMsg.Description,
                tmplMsg.RawText,
                templateFile.FilePath,
                tmplMsg.KeySpan,
                EquatableArray<ResolvedPlaceholderModel>.FromList(resolvedParams),
                EquatableArray<ResolvedLocaleMessageBody>.FromList(localeBodies)));
        }

        string hintName = SanitizeHintSegment(templateFile.Namespace) + "." + SanitizeHintSegment(templateFile.ClassName) + ".l10n.g.cs";
        return new ResolvedLocalizationCatalog(
            templateFile.Namespace,
            templateFile.ClassName,
            hintName,
            templateFile.Locale,
            templateFile.FilePath,
            EquatableArray<string>.FromList(supportedLocaleTags),
            EquatableArray<ResolvedMessageEntry>.FromList(resolvedMessages));
    }

    private static ResolvedLocaleMessageBody ResolveParentFallback(
        string localeTag,
        string key,
        List<ParsedFileModel> orderedLocales,
        Dictionary<string, int> localeIndexByTag,
        List<ResolvedLocaleMessageBody> alreadyResolved)
    {
        string? cursor = GetParentTag(localeTag);
        while (!string.IsNullOrEmpty(cursor))
        {
            if (localeIndexByTag.TryGetValue(cursor!, out int parentIdx) &&
                parentIdx < alreadyResolved.Count &&
                orderedLocales[parentIdx].MessagesByKey.ContainsKey(key))
            {
                return alreadyResolved[parentIdx];
            }

            cursor = GetParentTag(cursor!);
        }

        return alreadyResolved[0];
    }

    private static ParsedFileModel SelectTemplateFile(List<ParsedFileModel> files, string? defaultLocale)
    {
        for (int i = 0; i < files.Count; i++)
        {
            if (files[i].IsExplicitTemplate)
            {
                return files[i];
            }
        }

        if (!string.IsNullOrWhiteSpace(defaultLocale) && TryNormalizeBcp47(defaultLocale!, out string normDefault))
        {
            for (int i = 0; i < files.Count; i++)
            {
                if (string.Equals(files[i].Locale, normDefault, StringComparison.OrdinalIgnoreCase))
                {
                    return files[i];
                }
            }
        }

        for (int i = 0; i < files.Count; i++)
        {
            if (string.Equals(files[i].Locale, "en", StringComparison.OrdinalIgnoreCase))
            {
                return files[i];
            }
        }

        for (int i = 0; i < files.Count; i++)
        {
            if (files[i].Locale.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
            {
                return files[i];
            }
        }

        return files[0];
    }

    internal static bool TryNormalizeMemberName(string rawKey, out string memberName)
    {
        memberName = string.Empty;
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            return false;
        }

        var sb = new StringBuilder(rawKey.Length);
        bool capitalizeNext = true;
        for (int i = 0; i < rawKey.Length; i++)
        {
            char c = rawKey[i];
            if (c == '_' || c == '-' || c == '.' || char.IsWhiteSpace(c))
            {
                capitalizeNext = true;
                continue;
            }

            if (!char.IsLetterOrDigit(c))
            {
                return false;
            }

            if (sb.Length == 0 && char.IsDigit(c))
            {
                return false;
            }

            sb.Append(capitalizeNext ? char.ToUpperInvariant(c) : c);
            capitalizeNext = false;
        }

        if (sb.Length == 0)
        {
            return false;
        }

        memberName = sb.ToString();
        return true;
    }

    private static string? GetParentTag(string tag)
    {
        int dash = tag.LastIndexOf('-');
        return dash > 0 ? tag.Substring(0, dash) : null;
    }

    private static string SanitizeHintSegment(string value)
    {
        var sb = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '.' ? c : '_');
        }

        return sb.Length == 0 ? "Global" : sb.ToString();
    }
}
