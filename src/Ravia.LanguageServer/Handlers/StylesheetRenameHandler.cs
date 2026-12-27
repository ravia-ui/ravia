using Ravia.Compiler.Parsing;
using Ravia.Compiler.Styling;
using Ravia.LanguageServer.Projection;
using Ravia.LanguageServer.Protocol;
using Ravia.LanguageServer.Workspace;

namespace Ravia.LanguageServer.Handlers;

/// <summary>
/// Semantic <c>textDocument/prepareRename</c> and cross-file <c>textDocument/rename</c> handler for
/// M16 stylesheet symbols (<c>.class</c>, <c>@theme</c> tokens including all 11 <c>--color-*</c> Tailwind
/// prefixes, target-scoped <c>Target.variant</c>, and <c>@scope</c> / <c>&lt;StyleScope Name&gt;</c>).
/// Rebuild-only symbols (<c>@part</c>, targets, built-in utilities) return <see langword="null"/> from
/// <c>prepareRename</c> and throw <see cref="LspRequestException"/> (<c>-32602</c>) from <c>rename</c>.
/// </summary>
internal static partial class StylesheetRenameHandler
{
    private const int InvalidParamsErrorCode = -32602;

    private enum RenameSymbolKind : byte
    {
        None = 0,
        Class = 1,
        ThemeToken = 2,
        Variant = 3,
        Scope = 4,
    }

    private readonly record struct RenameTarget(
        RenameSymbolKind Kind,
        string OldName,
        LspRange TriggerRange,
        string Placeholder,
        ThemeTokenKind TokenKind = default,
        string? TokenStem = null,
        string? CanonicalTarget = null);

    public static Task<PrepareRenameResult?> HandlePrepareRenameAsync(
        OpenDocument document,
        LspPosition position,
        IRoslynWorkspace workspace,
        CancellationToken ct) =>
        HandlePrepareRenameAsync(document, position, workspace, openDocumentTexts: null, ct);

    public static async Task<PrepareRenameResult?> HandlePrepareRenameAsync(
        OpenDocument document,
        LspPosition position,
        IRoslynWorkspace workspace,
        IReadOnlyDictionary<string, string>? openDocumentTexts,
        CancellationToken ct)
    {
        IReadOnlyDictionary<string, string>? capturedOpenTexts = openDocumentTexts is not null
            ? BuildConsistentOpenSnapshot(document, openDocumentTexts, rejectConflictingAliases: false)
            : null;
        StylesheetIdeContext ctx = await workspace.GetStylesheetContextAsync(
            document,
            capturedOpenTexts,
            throwOnReadError: false,
            ct).ConfigureAwait(false);
        RenameTarget target = await ResolveRenameTargetAsync(
            document,
            position,
            workspace,
            ctx,
            capturedOpenTexts,
            throwOnIoError: false,
            ct).ConfigureAwait(false);
        if (target.Kind == RenameSymbolKind.None)
        {
            return null;
        }

        return new PrepareRenameResult
        {
            Range = target.TriggerRange,
            Placeholder = target.Placeholder,
        };
    }

    public static async Task<LspWorkspaceEdit> HandleRenameAsync(
        OpenDocument document,
        RenameParams request,
        IRoslynWorkspace workspace,
        IReadOnlyDictionary<string, string> openDocumentTexts,
        CancellationToken ct)
    {
        // Freeze one consistent open-document snapshot across context building, target resolution, and file scanning.
        IReadOnlyDictionary<string, string> capturedOpenTexts = BuildConsistentOpenSnapshot(
            document,
            openDocumentTexts,
            rejectConflictingAliases: true);
        StylesheetIdeContext ctx = await workspace.GetStylesheetContextAsync(
            document,
            capturedOpenTexts,
            throwOnReadError: true,
            ct).ConfigureAwait(false);

        RenameTarget target = await ResolveRenameTargetAsync(
            document,
            request.Position,
            workspace,
            ctx,
            capturedOpenTexts,
            throwOnIoError: true,
            ct).ConfigureAwait(false);
        if (target.Kind == RenameSymbolKind.None)
        {
            throw new LspRequestException(InvalidParamsErrorCode, "Symbol at cursor is rebuild-only or cannot be renamed.");
        }

        string rawNewName = (request.NewName ?? string.Empty).Trim();
        Dictionary<string, string> projectMarkupFiles = CollectProjectMarkupFiles(
            ctx.ProjectDirectory,
            document,
            capturedOpenTexts,
            out ProjectItemMembership markupMembership);

        var editsByUri = new Dictionary<string, List<(int Start, int Length, string NewText)>>(StringComparer.Ordinal);
        var textByUri = new Dictionary<string, string>(StringComparer.Ordinal);

        void AddEdit(string filePath, string fileText, int start, int length, string newText)
        {
            string uri = PositionMapper.FilePathToUri(filePath);
            textByUri[uri] = fileText;
            if (!editsByUri.TryGetValue(uri, out List<(int, int, string)>? list))
            {
                list = new List<(int, int, string)>();
                editsByUri[uri] = list;
            }

            list.Add((start, length, newText));
        }

        switch (target.Kind)
        {
            case RenameSymbolKind.Class:
                PerformClassRename(target, rawNewName, document, ctx, projectMarkupFiles, AddEdit);
                break;

            case RenameSymbolKind.ThemeToken:
                PerformThemeTokenRename(target, rawNewName, ctx, projectMarkupFiles, AddEdit);
                break;

            case RenameSymbolKind.Variant:
                await PerformVariantRenameAsync(target, rawNewName, ctx, projectMarkupFiles, markupMembership, document, workspace, capturedOpenTexts, ct, AddEdit).ConfigureAwait(false);
                break;

            case RenameSymbolKind.Scope:
                PerformScopeRename(target, rawNewName, ctx, projectMarkupFiles, AddEdit);
                break;
        }

        return BuildWorkspaceEdit(editsByUri, textByUri);
    }

    private static async Task<RenameTarget> ResolveRenameTargetAsync(
        OpenDocument document,
        LspPosition position,
        IRoslynWorkspace workspace,
        StylesheetIdeContext ctx,
        IReadOnlyDictionary<string, string>? openDocumentTextsOverride,
        bool throwOnIoError,
        CancellationToken ct)
    {
        if (IsInitiatingDocumentExcluded(document, ctx, throwOnIoError))
        {
            return default;
        }

        int offset = document.Positions.GetOffset(position);

        if (document.Kind != OpenDocumentKind.RaviaMarkup)
        {
            bool isThemeCss = document.Kind == OpenDocumentKind.ThemeCss;
            StylesheetCursorContext cursor = StylesheetCursorScanner.Detect(document.Text, offset, isThemeCss);
            return ResolveStylesheetRenameTarget(document, offset, cursor, ctx);
        }

        // .ravia markup document
        CursorContext mCtx = IncompleteCursorScanner.Detect(document.Text, offset);
        if (mCtx.Kind == CursorContextKind.TailwindClass)
        {
            if (!TryFindLiteralMarkupClassTokenAtOffset(document.Text, offset, out int tokStart, out int tokLen, out string token))
            {
                return default;
            }

            // 1. Public stylesheet class reference in Class="..."
            if (ctx.PublicCatalog.TryGetClass(token, out _))
            {
                return new RenameTarget(
                    RenameSymbolKind.Class,
                    token,
                    document.Positions.GetRange(tokStart, tokLen),
                    token);
            }

            // 2. Custom @theme color utility (any of the 11 prefixes, with optional stacked prefixes & /opacity)
            if (TryMatchCustomColorUtility(token, ctx.CustomTheme, out int stemOffsetInToken, out string colorStem) &&
                !ctx.JsonOwnedColorTokens.Contains(colorStem))
            {
                return new RenameTarget(
                    RenameSymbolKind.ThemeToken,
                    "--color-" + colorStem,
                    document.Positions.GetRange(tokStart + stemOffsetInToken, colorStem.Length),
                    "--color-" + colorStem,
                    ThemeTokenKind.Color,
                    colorStem);
            }

            return default;
        }

        if (mCtx.Kind == CursorContextKind.StyleVariantValue &&
            !string.IsNullOrWhiteSpace(mCtx.TargetTagName) &&
            !string.IsNullOrWhiteSpace(mCtx.AttributeName))
        {
            SemanticSnapshot? snapshot = openDocumentTextsOverride is not null
                ? await workspace.GetSemanticSnapshotAsync(document, openDocumentTextsOverride, ct).ConfigureAwait(false)
                : await workspace.GetSemanticSnapshotAsync(document, ct: ct).ConfigureAwait(false);
            RazorDocumentModel effectiveDoc = ParseInitiatingDocumentWithIncludedImports(
                document,
                ctx,
                openDocumentTextsOverride,
                throwOnIoError);
            ComponentMetadataTable compMeta = snapshot is not null && !snapshot.ComponentMetadata.IsEmpty
                ? snapshot.ComponentMetadata
                : ctx.ComponentMetadata;
            string effectiveNs = !string.IsNullOrWhiteSpace(snapshot?.EffectiveNamespace)
                ? snapshot!.EffectiveNamespace!
                : effectiveDoc.Namespace;
            string? canonical = StylesheetCompletionHelper.ResolveCanonicalTargetForMarkupTag(
                mCtx.TargetTagName!,
                mCtx.AttributeName,
                effectiveNs,
                effectiveDoc.Usings,
                compMeta);
            if (canonical is not null &&
                TryFindLiteralMarkupAttributeValueAtOffset(document.Text, offset, mCtx.AttributeName!, out int tokStart, out int tokLen, out string variant) &&
                ctx.PublicCatalog.TryGetVariant(canonical, variant, out _))
            {
                return new RenameTarget(
                    RenameSymbolKind.Variant,
                    variant,
                    document.Positions.GetRange(tokStart, tokLen),
                    variant,
                    CanonicalTarget: canonical);
            }

            return default;
        }

        if (mCtx.Kind == CursorContextKind.StyleScopeName)
        {
            if (TryFindLiteralMarkupAttributeValueAtOffset(document.Text, offset, "Name", out int tokStart, out int tokLen, out string scope) &&
                (ctx.PublicCatalog.TryGetScope(scope, out _) || ctx.ScopeDecls.Any(s => string.Equals(s.ScopeName, scope, StringComparison.Ordinal))))
            {
                return new RenameTarget(
                    RenameSymbolKind.Scope,
                    scope,
                    document.Positions.GetRange(tokStart, tokLen),
                    scope);
            }

            return default;
        }

        return default;
    }

    private static RenameTarget ResolveStylesheetRenameTarget(
        OpenDocument document,
        int offset,
        StylesheetCursorContext cursor,
        StylesheetIdeContext ctx)
    {
        switch (cursor.Kind)
        {
            case StylesheetCursorKind.ThemeBlockProperty:
            case StylesheetCursorKind.VarToken:
                {
                    if (!TryGetCssTokenSpan(document.Text, offset, stopAtDot: true, out int start, out int len, out string cssName))
                    {
                        return default;
                    }

                    if (!StylePropertySchema.TryClassifyThemeToken(cssName, out ThemeTokenKind kind, out string stem))
                    {
                        return default;
                    }

                    // Built-in semantic colors and JSON-owned (ravia.theme.json) colors cannot be renamed via CSS rename.
                    if (kind == ThemeTokenKind.Color &&
                        (TailwindColorTable.GetSemanticColorEntries().ContainsKey(stem) ||
                         CustomThemeParser.IsReservedColorTokenName(stem) ||
                         ctx.JsonOwnedColorTokens.Contains(stem)))
                    {
                        return default;
                    }

                    bool declared = ctx.ThemeTokenDecls.Any(d => string.Equals(d.CssName, cssName, StringComparison.Ordinal));
                    if (!declared)
                    {
                        return default;
                    }

                    return new RenameTarget(
                        RenameSymbolKind.ThemeToken,
                        cssName,
                        document.Positions.GetRange(start, len),
                        cssName,
                        kind,
                        stem);
                }

            case StylesheetCursorKind.ScopeName:
                {
                    if (!TryGetCssTokenSpan(document.Text, offset, stopAtDot: true, out int start, out int len, out string scopeName))
                    {
                        return default;
                    }

                    return new RenameTarget(
                        RenameSymbolKind.Scope,
                        scopeName,
                        document.Positions.GetRange(start, len),
                        scopeName);
                }

            case StylesheetCursorKind.TargetVariant:
                {
                    if (string.IsNullOrEmpty(cursor.TargetLocalName) ||
                        !ctx.ManifestTable.TryResolveTarget(cursor.TargetAlias, cursor.TargetLocalName!, out string canonical, out _, out _, out _) ||
                        !TryGetCssTokenSpan(document.Text, offset, stopAtDot: true, out int start, out int len, out string variant))
                    {
                        return default;
                    }

                    return new RenameTarget(
                        RenameSymbolKind.Variant,
                        variant,
                        document.Positions.GetRange(start, len),
                        variant,
                        CanonicalTarget: canonical);
                }

            case StylesheetCursorKind.TopLevelSelector:
                {
                    if (!TryGetCssTokenSpan(document.Text, offset, stopAtDot: false, out int start, out int len, out string sel))
                    {
                        return default;
                    }

                    if (sel.StartsWith(".", StringComparison.Ordinal) && sel.Length > 1)
                    {
                        string clsName = sel.Substring(1);
                        return new RenameTarget(
                            RenameSymbolKind.Class,
                            clsName,
                            document.Positions.GetRange(start + 1, len - 1),
                            clsName);
                    }

                    // Target.variant when cursor sits on the variant segment after '.'
                    int slash = sel.IndexOf('/');
                    int dot = sel.IndexOf('.', slash >= 0 ? slash + 1 : 0);
                    if (dot > 0 && offset > start + dot)
                    {
                        string? alias = slash > 0 ? sel.Substring(0, slash) : null;
                        string local = slash > 0 ? sel.Substring(slash + 1, dot - slash - 1) : sel.Substring(0, dot);
                        string variant = sel.Substring(dot + 1);
                        if (variant.Length > 0 &&
                            ctx.ManifestTable.TryResolveTarget(alias, local, out string canonical, out _, out _, out _))
                        {
                            return new RenameTarget(
                                RenameSymbolKind.Variant,
                                variant,
                                document.Positions.GetRange(start + dot + 1, variant.Length),
                                variant,
                                CanonicalTarget: canonical);
                        }
                    }

                    // Targets, aliases, @theme, @scope keyword -> rebuild-only / non-renameable.
                    return default;
                }

            case StylesheetCursorKind.ApplyToken:
                {
                    if (!TryGetCssTokenSpan(document.Text, offset, stopAtDot: false, out int start, out int len, out string tok))
                    {
                        return default;
                    }

                    // Local .class helper referenced in @apply
                    if (document.ParsedStylesheet.HasValue &&
                        HasClassBlock(document.ParsedStylesheet.Value, tok))
                    {
                        return new RenameTarget(
                            RenameSymbolKind.Class,
                            tok,
                            document.Positions.GetRange(start, len),
                            tok);
                    }

                    // Custom @theme color utility referenced in @apply
                    if (TryMatchCustomColorUtility(tok, ctx.CustomTheme, out int stemOffsetInTok, out string colorStem) &&
                        !ctx.JsonOwnedColorTokens.Contains(colorStem))
                    {
                        return new RenameTarget(
                            RenameSymbolKind.ThemeToken,
                            "--color-" + colorStem,
                            document.Positions.GetRange(start + stemOffsetInTok, colorStem.Length),
                            "--color-" + colorStem,
                            ThemeTokenKind.Color,
                            colorStem);
                    }

                    return default;
                }

            // @part, TargetAliasMember, properties -> rebuild-only / non-renameable.
            default:
                return default;
        }
    }

    private static void PerformClassRename(
        RenameTarget target,
        string newName,
        OpenDocument triggerDoc,
        StylesheetIdeContext ctx,
        Dictionary<string, string> projectMarkupFiles,
        Action<string, string, int, int, string> addEdit)
    {
        if (!IsValidClassIdentifier(newName))
        {
            throw new LspRequestException(InvalidParamsErrorCode, $"Invalid stylesheet class identifier '{newName}'.");
        }

        if (IsTailwindUtilityName(newName, ctx.CustomTheme))
        {
            throw new LspRequestException(InvalidParamsErrorCode, $"Class name '{newName}' collides with a built-in Tailwind utility.");
        }

        if (string.Equals(target.OldName, newName, StringComparison.Ordinal))
        {
            return;
        }

        // Classify private (single-file) vs public (cross-file):
        // Cross-file whenever declared in >= 2 systems OR referenced in any project .ravia Class="...".
        int declaringSystemCount = 0;
        for (int i = 0; i < ctx.SourceFiles.Count; i++)
        {
            if (ctx.ParsedByPath.TryGetValue(ctx.SourceFiles[i].Path, out ParsedStylesheetDocument parsed) &&
                HasClassBlock(parsed, target.OldName))
            {
                declaringSystemCount++;
            }
        }

        var markupOccurrences = new List<(string Path, string Text, int Start, int Length)>();
        foreach (KeyValuePair<string, string> kvp in projectMarkupFiles)
        {
            ScanMarkupClassTokenOccurrences(kvp.Key, kvp.Value, target.OldName, markupOccurrences);
        }

        bool isCrossFile = declaringSystemCount >= 2 || markupOccurrences.Count > 0 || triggerDoc.Kind == OpenDocumentKind.RaviaMarkup;

        // Collision check in all target stylesheets.
        for (int i = 0; i < ctx.SourceFiles.Count; i++)
        {
            StylesheetSourceFile sf = ctx.SourceFiles[i];
            if (!isCrossFile && !PathsMatch(sf.Path, triggerDoc.FilePath)) continue;
            if (ctx.ParsedByPath.TryGetValue(sf.Path, out ParsedStylesheetDocument parsed) &&
                HasClassBlock(parsed, newName))
            {
                throw new LspRequestException(InvalidParamsErrorCode, $"Class '.{newName}' already exists in '{Path.GetFileName(sf.Path)}'.");
            }
        }

        for (int i = 0; i < ctx.SourceFiles.Count; i++)
        {
            StylesheetSourceFile sf = ctx.SourceFiles[i];
            if (!isCrossFile && !PathsMatch(sf.Path, triggerDoc.FilePath)) continue;
            ScanCssClassRenameEdits(sf.Path, sf.Content, target.OldName, newName, addEdit);
        }

        if (isCrossFile)
        {
            for (int i = 0; i < markupOccurrences.Count; i++)
            {
                (string path, string text, int start, int len) = markupOccurrences[i];
                addEdit(path, text, start, len, newName);
            }
        }
    }

    private static void PerformThemeTokenRename(
        RenameTarget target,
        string rawNewName,
        StylesheetIdeContext ctx,
        Dictionary<string, string> projectMarkupFiles,
        Action<string, string, int, int, string> addEdit)
    {
        string expectedPrefix = StylePropertySchema.GetThemeTokenPrefix(target.TokenKind);
        string newCssName;
        string newStem;

        if (rawNewName.StartsWith("--", StringComparison.Ordinal))
        {
            if (!StylePropertySchema.TryClassifyThemeToken(rawNewName, out ThemeTokenKind newKind, out string stem) ||
                newKind != target.TokenKind)
            {
                throw new LspRequestException(InvalidParamsErrorCode, $"Token rename must preserve the '{expectedPrefix}*' prefix.");
            }

            newCssName = rawNewName;
            newStem = stem;
        }
        else
        {
            newStem = rawNewName;
            newCssName = expectedPrefix + rawNewName;
        }

        if (!CustomThemeParser.IsValidThemeTokenName(newStem))
        {
            throw new LspRequestException(InvalidParamsErrorCode, $"Invalid @theme token name '{rawNewName}' (must match lowercase '[a-z][a-z0-9-]*' without trailing '-').");
        }

        if (target.TokenKind == ThemeTokenKind.Color &&
            target.TokenStem is not null &&
            ctx.JsonOwnedColorTokens.Contains(target.TokenStem))
        {
            throw new LspRequestException(InvalidParamsErrorCode, $"Color token '--color-{target.TokenStem}' is declared in 'ravia.theme.json' and cannot be renamed via CSS rename.");
        }

        if (string.Equals(target.OldName, newCssName, StringComparison.Ordinal))
        {
            return;
        }

        if (target.TokenKind == ThemeTokenKind.Color &&
            (CustomThemeParser.IsReservedColorTokenName(newStem) ||
             TailwindColorTable.GetSemanticColorEntries().ContainsKey(newStem)))
        {
            throw new LspRequestException(InvalidParamsErrorCode, $"Token '{newCssName}' collides with a built-in or reserved Tailwind color.");
        }

        bool collidesWithExisting =
            ctx.ThemeTokenDecls.Any(d => string.Equals(d.CssName, newCssName, StringComparison.Ordinal)) ||
            (target.TokenKind == ThemeTokenKind.Color &&
             (ctx.CustomTheme.TryGetColor(newStem, out _) || ctx.JsonOwnedColorTokens.Contains(newStem))) ||
            (target.TokenKind != ThemeTokenKind.Color &&
             ctx.CustomTheme.TryGetNonColorToken(target.TokenKind, newStem, out _));
        if (collidesWithExisting)
        {
            throw new LspRequestException(InvalidParamsErrorCode, $"Token '{newCssName}' is already declared.");
        }

        CustomThemeModel renamedTheme = target.TokenKind == ThemeTokenKind.Color && target.TokenStem is not null
            ? BuildRenamedColorTheme(ctx.CustomTheme, target.TokenStem, newStem)
            : ctx.CustomTheme;

        if (target.TokenKind == ThemeTokenKind.Color && target.TokenStem is not null)
        {
            // M26: Reject if the renamed color would collide with any existing generated RaviaThemeTokens
            // property or *Slot constant (e.g. --color-brand -> BrandSlot vs --color-brand-slot -> BrandSlot).
            if (RaviaThemeTokensEmitter.HasColorMemberCollision(ctx.CustomTheme, target.TokenStem, newStem, out string? collidingMember))
            {
                throw new LspRequestException(
                    InvalidParamsErrorCode,
                    $"Renaming '--color-{target.TokenStem}' to '--color-{newStem}' collides with generated member 'RaviaThemeTokens.{collidingMember}'.");
            }

            // H5: Reject if renaming the color turns any existing valid stylesheet .class declaration into
            // a Tailwind utility (which ComponentStyleResolver rejects with RAV093).
            for (int i = 0; i < ctx.SourceFiles.Count; i++)
            {
                StylesheetSourceFile sf = ctx.SourceFiles[i];
                if (!ctx.ParsedByPath.TryGetValue(sf.Path, out ParsedStylesheetDocument parsed))
                {
                    continue;
                }

                for (int b = 0; b < parsed.Blocks.Length; b++)
                {
                    ParsedStyleBlock blk = parsed.Blocks[b];
                    if (blk.Kind != ParsedStyleRuleKind.ClassHelper)
                    {
                        continue;
                    }

                    if (!IsTailwindUtilityName(blk.Name, ctx.CustomTheme) &&
                        IsTailwindUtilityName(blk.Name, renamedTheme))
                    {
                        throw new LspRequestException(
                            InvalidParamsErrorCode,
                            $"Renaming '--color-{target.TokenStem}' to '--color-{newStem}' would cause existing class '.{blk.Name}' in '{Path.GetFileName(sf.Path)}' to collide with a Tailwind utility (RAV093).");
                    }
                }
            }
        }

        // 1. Rename declarations & var(--...) in theme CSS files and all Styles/*.ravia.css files.
        for (int i = 0; i < ctx.ThemeFiles.Count; i++)
        {
            if (ctx.ThemeFiles[i].IsCss)
            {
                ScanCssCustomPropertyOccurrences(ctx.ThemeFiles[i].Path, ctx.ThemeFiles[i].Content, target.OldName, newCssName, addEdit);
            }
        }

        for (int i = 0; i < ctx.SourceFiles.Count; i++)
        {
            StylesheetSourceFile sf = ctx.SourceFiles[i];
            ScanCssCustomPropertyOccurrences(sf.Path, sf.Content, target.OldName, newCssName, addEdit);
            if (target.TokenKind == ThemeTokenKind.Color && target.TokenStem is not null)
            {
                ScanCssApplyColorUtilityOccurrences(sf.Path, sf.Content, target.TokenStem, newStem, ctx.CustomTheme, renamedTheme, addEdit);
            }
        }

        // 2. For --color-*, rename all 11 Tailwind color prefixes in project .ravia/.razor Class="...".
        if (target.TokenKind == ThemeTokenKind.Color && target.TokenStem is not null)
        {
            foreach (KeyValuePair<string, string> kvp in projectMarkupFiles)
            {
                ScanMarkupColorUtilityOccurrences(kvp.Key, kvp.Value, target.TokenStem, newStem, ctx.CustomTheme, renamedTheme, addEdit);
            }
        }
    }

    private static async Task PerformVariantRenameAsync(
        RenameTarget target,
        string newName,
        StylesheetIdeContext ctx,
        Dictionary<string, string> projectMarkupFiles,
        ProjectItemMembership markupMembership,
        OpenDocument triggerDoc,
        IRoslynWorkspace workspace,
        IReadOnlyDictionary<string, string> openDocumentTexts,
        CancellationToken ct,
        Action<string, string, int, int, string> addEdit)
    {
        if (!ComponentStyleParser.IsValidSimpleIdentifier(newName))
        {
            throw new LspRequestException(InvalidParamsErrorCode, $"Invalid variant identifier '{newName}'.");
        }

        if (string.Equals(target.OldName, newName, StringComparison.Ordinal) || target.CanonicalTarget is null)
        {
            return;
        }

        if (ctx.PublicCatalog.TryGetVariant(target.CanonicalTarget, newName, out _))
        {
            throw new LspRequestException(InvalidParamsErrorCode, $"Variant '{target.CanonicalTarget}.{newName}' already exists.");
        }

        // 1. Update matching Target.old selectors across Styles/*.ravia.css.
        for (int i = 0; i < ctx.SourceFiles.Count; i++)
        {
            StylesheetSourceFile sf = ctx.SourceFiles[i];
            ScanCssVariantRenameEdits(sf.Path, sf.Content, target.CanonicalTarget, target.OldName, newName, ctx.ManifestTable, addEdit);
        }

        // 2. Update matching Variant/StyleVariant attributes in project .ravia/.razor files
        //    using each page's own effective namespace and ONLY project-included _Imports.ravia files
        //    read strictly from the captured project snapshot (never bypassed disk reads).
        ComponentMetadataTable compMeta = ctx.ComponentMetadata;
        if (triggerDoc.Kind == OpenDocumentKind.RaviaMarkup)
        {
            SemanticSnapshot? snapshot = await workspace.GetSemanticSnapshotAsync(triggerDoc, openDocumentTexts, ct).ConfigureAwait(false);
            if (snapshot is not null && !snapshot.ComponentMetadata.IsEmpty)
            {
                compMeta = snapshot.ComponentMetadata;
            }
        }

        string effectiveProjectDir = !string.IsNullOrWhiteSpace(ctx.ProjectDirectory)
            ? ctx.ProjectDirectory
            : triggerDoc.ProjectDirectory;
        DiscoveredProjectInfo? projectInfo = !string.IsNullOrWhiteSpace(effectiveProjectDir) && Directory.Exists(effectiveProjectDir)
            ? ProjectDiscovery.DiscoverForFile(Path.Combine(effectiveProjectDir, "_"))
            : null;
        string? effectiveRootNs = ctx.RootNamespace ?? projectInfo?.RootNamespace;

        foreach (KeyValuePair<string, string> kvp in projectMarkupFiles)
        {
            if (RazorParser.IsImportsFilePath(kvp.Key))
            {
                continue;
            }

            RazorDocumentModel parsedPage = ParsePageWithIncludedImports(
                kvp.Key,
                kvp.Value,
                effectiveProjectDir,
                effectiveRootNs,
                projectInfo,
                markupMembership,
                projectMarkupFiles);

            ScanMarkupVariantRenameEdits(
                kvp.Key,
                kvp.Value,
                target.CanonicalTarget,
                target.OldName,
                newName,
                parsedPage.Namespace,
                parsedPage.Usings,
                compMeta,
                addEdit);
        }
    }

    private static void PerformScopeRename(
        RenameTarget target,
        string newName,
        StylesheetIdeContext ctx,
        Dictionary<string, string> projectMarkupFiles,
        Action<string, string, int, int, string> addEdit)
    {
        if (!ComponentStyleParser.IsValidSimpleIdentifier(newName))
        {
            throw new LspRequestException(InvalidParamsErrorCode, $"Invalid scope identifier '{newName}'.");
        }

        if (string.Equals(target.OldName, newName, StringComparison.Ordinal))
        {
            return;
        }

        if (ctx.PublicCatalog.TryGetScope(newName, out _) ||
            ctx.ScopeDecls.Any(s => string.Equals(s.ScopeName, newName, StringComparison.Ordinal)))
        {
            throw new LspRequestException(InvalidParamsErrorCode, $"Scope '@scope {newName}' already exists.");
        }

        for (int i = 0; i < ctx.ScopeDecls.Count; i++)
        {
            ScopeDeclSpan sc = ctx.ScopeDecls[i];
            if (!string.Equals(sc.ScopeName, target.OldName, StringComparison.Ordinal)) continue;
            string text = FindSourceText(sc.FilePath, ctx);
            addEdit(sc.FilePath, text, sc.NameSpan.StartOffset, sc.NameSpan.Length, newName);
        }

        foreach (KeyValuePair<string, string> kvp in projectMarkupFiles)
        {
            ScanMarkupScopeRenameEdits(kvp.Key, kvp.Value, target.OldName, newName, addEdit);
        }
    }
}
