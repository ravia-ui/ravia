using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Assets;
using Ravia.Compiler.Diagnostics;
using Ravia.Compiler.Emission;
using Ravia.Compiler.Localization;
using Ravia.Compiler.Parsing;
using Ravia.Compiler.Previews;
using Ravia.Compiler.Routing;
using Ravia.Compiler.Styling;
using Ravia.Compiler.WebCss;

namespace Ravia.Compiler;

/// <summary>
/// Roslyn <see cref="IIncrementalGenerator"/> compiling portable Ravia <c>.ravia</c>/<c>.razor</c> files,
/// folder-scoped <c>_Imports.ravia</c>, project-root custom themes, embedded asset packages, DI constructors,
/// and Tailwind utility classes into zero-GC, Hot-Reload-safe, NativeAOT-compatible C# components.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class RaviaRazorGenerator : IIncrementalGenerator
{
    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // Emit [Embedded] SupplyParameterFromQueryAttribute & RouteOptionsAttribute only when Ravia.Navigation is referenced,
        // avoiding unnecessary generated trees in non-navigation compilations.
        IncrementalValueProvider<(bool HasNavigation, bool NeedsEmbeddedAttr)> routingAttrState = context.CompilationProvider
            .Select(static (compilation, _) =>
            {
                bool hasNav = compilation.GetTypeByMetadataName("Ravia.Navigation.RouteRegistry") is not null;
                if (!hasNav)
                {
                    return (false, false);
                }

                bool hasEmbedded = compilation.Assembly.GetTypeByMetadataName("Microsoft.CodeAnalysis.EmbeddedAttribute") is not null;
                return (true, !hasEmbedded);
            });

        context.RegisterSourceOutput(routingAttrState, static (spc, state) =>
        {
            if (state.HasNavigation)
            {
                spc.AddSource(
                    RaviaRoutingAttributesSource.HintName,
                    RaviaRoutingAttributesSource.BuildSource(state.NeedsEmbeddedAttr));
            }
        });

        IncrementalValueProvider<ProjectOptionsModel> projectOptions = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
            {
                provider.GlobalOptions.TryGetValue("build_property.RootNamespace", out string? rootNs);
                provider.GlobalOptions.TryGetValue("build_property.ProjectDir", out string? projectDir);
                provider.GlobalOptions.TryGetValue("build_property._RaviaAssetManifest", out string? assetManifest);
                provider.GlobalOptions.TryGetValue("build_property._RaviaFontManifest", out string? fontManifest);
                provider.GlobalOptions.TryGetValue("build_property._RaviaGlobalUsings", out string? globalUsings);
                provider.GlobalOptions.TryGetValue("build_property._RaviaPackageId", out string? packageId);
                return new ProjectOptionsModel(
                    rootNs,
                    projectDir,
                    ParseAssetManifest(assetManifest),
                    FontPackageTable.ParseManifest(fontManifest),
                    ParseGlobalUsings(globalUsings),
                    string.IsNullOrWhiteSpace(packageId) ? null : packageId!.Trim());
            });

        IncrementalValueProvider<string?> assemblyNameProvider = context.CompilationProvider
            .Select(static (compilation, _) => compilation.AssemblyName);

        // Emit compile-time [assembly: RaviaAssetPackage(...)] anchor whenever <RaviaAsset> items exist.
        context.RegisterSourceOutput(
            projectOptions.Combine(assemblyNameProvider),
            static (spc, pair) =>
            {
                ProjectOptionsModel opts = pair.Left;
                string? effectivePackageId = opts.PackageId ?? pair.Right;
                string? source = RaviaAssetPackageEmitter.Emit(effectivePackageId, opts.Assets);
                if (source is not null)
                {
                    spc.AddSource(RaviaAssetPackageEmitter.HintName, source);
                }

                for (int i = 0; i < opts.Fonts.Diagnostics.Length; i++)
                {
                    FontManifestDiagnostic d = opts.Fonts.Diagnostics[i];
                    spc.ReportDiagnostic(Diagnostic.Create(
                        RaviaDiagnostics.InvalidRaviaFont,
                        Location.None,
                        d.Subject,
                        d.Message));
                }

                string? fontPkgSource = RaviaFontPackageEmitter.EmitPackageManifest(
                    effectivePackageId,
                    opts.RootNamespace,
                    opts.Fonts.Entries);
                if (fontPkgSource is not null)
                {
                    spc.AddSource(RaviaFontPackageEmitter.PackageHintName, fontPkgSource);
                }
            });

        // Discover local + referenced [assembly: RaviaFontPackage] manifests and emit consumer-side NativeAOT bootstrap.
        IncrementalValueProvider<FontPackageTable> fontPackages = context.CompilationProvider
            .Combine(projectOptions)
            .Select(static (pair, ct) => FontPackageTable.Build(
                pair.Left,
                pair.Right.PackageId,
                pair.Right.Fonts.Entries,
                ct));

        context.RegisterSourceOutput(
            fontPackages.Combine(projectOptions.Combine(assemblyNameProvider)),
            static (spc, pair) =>
            {
                FontPackageTable table = pair.Left;
                string? effectivePackageId = pair.Right.Left.PackageId ?? pair.Right.Right;
                string? bootstrapSource = RaviaFontPackageEmitter.EmitConsumerBootstrap(effectivePackageId, table);
                if (bootstrapSource is not null)
                {
                    spc.AddSource(RaviaFontPackageEmitter.BootstrapHintName, bootstrapSource);
                }
            });

        // Parse project-root ravia.theme.json / ravia.theme.css into custom GPU slots (24..63) + built-in overrides.
        IncrementalValuesProvider<ThemeSourceFile> rawThemeFiles = context.AdditionalTextsProvider
            .Where(static text => IsThemeCandidateFile(text.Path))
            .Select(static (text, ct) => new ThemeSourceFile(
                text.Path,
                text.GetText(ct)?.ToString() ?? string.Empty,
                text.Path.EndsWith(".css", StringComparison.OrdinalIgnoreCase)));

        IncrementalValueProvider<CustomThemeModel> customTheme = rawThemeFiles
            .Collect()
            .Combine(projectOptions)
            .Select(static (pair, _) =>
            {
                ImmutableArray<ThemeSourceFile> all = pair.Left;
                string? projectDir = pair.Right.ProjectDir;
                if (all.IsDefaultOrEmpty)
                {
                    return CustomThemeModel.Empty;
                }

                var rootFiles = new List<ThemeSourceFile>(all.Length);
                for (int i = 0; i < all.Length; i++)
                {
                    if (CustomThemeParser.IsRootThemeFile(all[i].Path, projectDir))
                    {
                        rootFiles.Add(all[i]);
                    }
                }

                return rootFiles.Count == 0
                    ? CustomThemeModel.Empty
                    : CustomThemeParser.Parse(EquatableArray<ThemeSourceFile>.FromList(rootFiles));
            });

        context.RegisterSourceOutput(
            projectOptions.Combine(customTheme),
            static (spc, pair) =>
            {
                ProjectOptionsModel opts = pair.Left;
                CustomThemeModel theme = pair.Right;
                for (int i = 0; i < theme.Diagnostics.Length; i++)
                {
                    CustomThemeDiagnostic d = theme.Diagnostics[i];
                    Location loc = string.IsNullOrEmpty(d.FilePath)
                        ? Location.None
                        : d.Span.ToLocation(d.FilePath);
                    spc.ReportDiagnostic(Diagnostic.Create(
                        RaviaDiagnostics.Resolve(d.DiagnosticId),
                        loc,
                        d.Subject,
                        d.Message));
                }

                string? themeSource = RaviaThemeTokensEmitter.Emit(opts.RootNamespace, theme);
                if (themeSource is not null)
                {
                    spc.AddSource(RaviaThemeTokensEmitter.HintName, themeSource);
                }
            });

        var resolverManifest = context.AnalyzerConfigOptionsProvider.Select(static (provider, _) =>
        {
            var options = provider.GlobalOptions;
            if (!options.TryGetValue("build_property.RaviaModelResolver", out string? enabled) ||
                !string.Equals(enabled, "true", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return options.TryGetValue("build_property._RaviaAssetManifest", out string? raw) ? raw : string.Empty;
        });
        context.RegisterSourceOutput(context.CompilationProvider.Combine(projectOptions).Combine(resolverManifest),
            static (spc, pair) =>
            {
                if (pair.Right is { } raw)
                {
                    var opts = pair.Left.Right;
                    ModelResolverEmitter.Emit(spc, pair.Left.Left, opts.PackageId, opts.Assets, raw);
                }
            });

        // Discover cross-package [assembly: RaviaAssetPackage] manifests + local <RaviaAsset> files.
        IncrementalValueProvider<AssetPackageTable> assetPackages = context.CompilationProvider
            .Combine(projectOptions)
            .Select(static (pair, ct) => AssetPackageTable.Build(
                pair.Left,
                pair.Right.PackageId,
                pair.Right.Assets,
                ct));

        IncrementalValuesProvider<RazorSourceFile> razorFiles = context.AdditionalTextsProvider
            .Where(static text => IsRaviaMarkupFile(text.Path))
            .Select(static (text, ct) => new RazorSourceFile(
                text.Path,
                text.GetText(ct)?.ToString() ?? string.Empty));

        IncrementalValueProvider<EquatableArray<PartialMethodSignature>> partialMethods = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (node, _) =>
                    node is MethodDeclarationSyntax m &&
                    m.ParameterList.Parameters.Count <= 3 &&
                    m.Parent is ClassDeclarationSyntax cls &&
                    cls.Modifiers.Any(SyntaxKind.PartialKeyword),
                transform: static (ctx, _) => EventHandlerSignatureTable.TryExtract((MethodDeclarationSyntax)ctx.Node))
            .Where(static sig => sig.HasValue)
            .Select(static (sig, _) => sig!.Value)
            .Collect()
            .Select(static (arr, _) => EventHandlerSignatureTable.Normalize(arr));

        IncrementalValuesProvider<RazorDocumentModel> parsedRazorFiles = razorFiles
            .Combine(projectOptions)
            .Select(static (pair, _) => RazorParser.Parse(
                pair.Left.Path,
                pair.Left.Content,
                pair.Right.RootNamespace,
                pair.Right.ProjectDir));

        // Partition _Imports.ravia / _Imports.razor BEFORE component metadata & preview discovery
        // so edits to any regular component do not invalidate other components via _Imports.
        IncrementalValuesProvider<RazorDocumentModel> importsFiles = parsedRazorFiles
            .Where(static doc => doc.IsImportsFile);

        IncrementalValuesProvider<RazorDocumentModel> componentFiles = parsedRazorFiles
            .Where(static doc => !doc.IsImportsFile);

        // Surface diagnostics inside _Imports.ravia / _Imports.razor directly.
        context.RegisterSourceOutput(importsFiles, static (spc, impDoc) =>
        {
            for (int i = 0; i < impDoc.Diagnostics.Length; i++)
            {
                RazorDiagnosticInfo info = impDoc.Diagnostics[i];
                DiagnosticDescriptor descriptor = RaviaDiagnostics.Resolve(info.Id);
                Location location = info.Span.ToLocation(impDoc.FilePath);
                Diagnostic diag = info.Arg1 is null
                    ? Diagnostic.Create(descriptor, location, info.Arg0)
                    : Diagnostic.Create(descriptor, location, info.Arg0, info.Arg1);
                spc.ReportDiagnostic(diag);
            }
        });

        IncrementalValueProvider<EquatableArray<RazorDocumentModel>> collectedImports = importsFiles
            .Collect()
            .Select(static (arr, _) => ToEquatableArray(arr));

        IncrementalValuesProvider<RazorDocumentModel> mergedComponentFiles = componentFiles
            .Combine(collectedImports.Combine(projectOptions))
            .Select(static (pair, _) => RazorImportsResolver.MergeForDocument(
                pair.Left,
                pair.Right.Left,
                pair.Right.Right.GlobalUsings,
                pair.Right.Right.ProjectDir));

        // Parse .arb / .ravia.l10n.json localization catalogs with narrow insulated options.
        IncrementalValueProvider<LocalizationGlobalOptions> localizationGlobalOptions = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
            {
                provider.GlobalOptions.TryGetValue("build_property.RootNamespace", out string? rootNs);
                provider.GlobalOptions.TryGetValue("build_property.RaviaLocalizationDefaultLocale", out string? defaultLocale);
                provider.GlobalOptions.TryGetValue("build_property.RaviaLocalizationClassName", out string? className);
                provider.GlobalOptions.TryGetValue("build_property.RaviaLocalizationNamespace", out string? l10nNs);
                return new LocalizationGlobalOptions(rootNs, defaultLocale, className, l10nNs);
            });

        IncrementalValuesProvider<LocalizationSourceFile> localizationFiles = context.AdditionalTextsProvider
            .Where(static text => LocalizationCatalogParser.IsLocalizationFile(text.Path))
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Select(static (pair, ct) =>
            {
                AdditionalText text = pair.Left;
                Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions fileOpts = pair.Right.GetOptions(text);
                fileOpts.TryGetValue("build_metadata.AdditionalFiles.RaviaLocalizationClassName", out string? className);
                fileOpts.TryGetValue("build_metadata.AdditionalFiles.RaviaLocalizationNamespace", out string? l10nNs);
                fileOpts.TryGetValue("build_metadata.AdditionalFiles.RaviaLocalizationLocale", out string? locale);
                fileOpts.TryGetValue("build_metadata.AdditionalFiles.RaviaLocalizationIsTemplate", out string? isTemplateRaw);
                bool isTemplate = string.Equals(isTemplateRaw?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
                return new LocalizationSourceFile(
                    text.Path,
                    text.GetText(ct)?.ToString() ?? string.Empty,
                    new LocalizationFileOptions(className, l10nNs, locale, isTemplate));
            });

        IncrementalValueProvider<LocalizationParseResult> localizationResult = localizationFiles
            .Collect()
            .Combine(localizationGlobalOptions)
            .Select(static (pair, _) => LocalizationCatalogParser.Parse(ToEquatableArray(pair.Left), pair.Right))
            .WithTrackingName("RaviaLocalization");

        context.RegisterSourceOutput(localizationResult, static (spc, result) =>
        {
            for (int i = 0; i < result.Diagnostics.Length; i++)
            {
                LocalizationDiagnosticInfo info = result.Diagnostics[i];
                DiagnosticDescriptor descriptor = RaviaDiagnostics.Resolve(info.Id);
                Location location = string.IsNullOrEmpty(info.FilePath)
                    ? Location.None
                    : info.Span.ToLocation(info.FilePath);
                Diagnostic diag = info.Arg1 is null
                    ? Diagnostic.Create(descriptor, location, info.Arg0)
                    : Diagnostic.Create(descriptor, location, info.Arg0, info.Arg1);
                spc.ReportDiagnostic(diag);
            }

            for (int i = 0; i < result.Catalogs.Length; i++)
            {
                ResolvedLocalizationCatalog catalog = result.Catalogs[i];
                spc.AddSource(catalog.HintName, LocalizationCodeEmitter.Emit(catalog));
            }
        });

        IncrementalValueProvider<EquatableArray<string>> generatedLocalizationTypes = localizationResult
            .Select(static (res, _) => res.GetCatalogFullTypeNames());

        IncrementalValueProvider<ComponentMetadataTable> componentMetadata = context.CompilationProvider
            .Combine(mergedComponentFiles.Collect().Combine(generatedLocalizationTypes))
            .Select(static (pair, ct) => ComponentMetadataTable.Build(pair.Left, pair.Right.Left, ct, pair.Right.Right));

        IncrementalValueProvider<WebEmissionCapabilities> webCapabilities = context.AnalyzerConfigOptionsProvider
            .Combine(context.CompilationProvider)
            .Select(static (pair, _) =>
            {
                bool shouldEmitWeb;
                pair.Left.GlobalOptions.TryGetValue("build_property.RaviaEmitWeb", out string? rawEmitWeb);
                if (!string.IsNullOrWhiteSpace(rawEmitWeb))
                {
                    if (string.Equals(rawEmitWeb!.Trim(), "false", StringComparison.OrdinalIgnoreCase))
                    {
                        shouldEmitWeb = false;
                    }
                    else if (string.Equals(rawEmitWeb.Trim(), "true", StringComparison.OrdinalIgnoreCase))
                    {
                        shouldEmitWeb = true;
                    }
                    else
                    {
                        shouldEmitWeb = pair.Right.GetTypeByMetadataName("Ravia.Web.IRaviaWebRenderable") is not null;
                    }
                }
                else
                {
                    shouldEmitWeb = pair.Right.GetTypeByMetadataName("Ravia.Web.IRaviaWebRenderable") is not null;
                }

                if (!shouldEmitWeb)
                {
                    return WebEmissionCapabilities.Disabled;
                }

                bool hasCssReg = pair.Right.GetTypeByMetadataName("Ravia.Web.RaviaWebCssRegistry") is not null;
                bool hasAssetReg = pair.Right.GetTypeByMetadataName("Ravia.Web.RaviaWebAssetRegistry") is not null;
                INamedTypeSymbol? builderSym = pair.Right.GetTypeByMetadataName("Ravia.Web.WebTreeBuilder");
                bool hasChildClassHint = builderSym is not null && !builderSym.GetMembers("SetNextChildClassHint").IsEmpty;
                bool hasIconAssetApi = builderSym is not null &&
                    !builderSym.GetMembers("IconSrc").IsEmpty &&
                    !builderSym.GetMembers("IconAsset").IsEmpty;
                bool hasImageFocalZoomApi = false;
                bool hasImageAriaApi = false;
                bool hasExtendedOverlay = false;
                if (builderSym is not null)
                {
                    foreach (ISymbol member in builderSym.GetMembers("Image"))
                    {
                        if (member is IMethodSymbol method)
                        {
                            if (method.Parameters.Length >= 9)
                            {
                                hasImageFocalZoomApi = true;
                            }

                            if (method.Parameters.Length >= 11)
                            {
                                bool hasAriaLabel = false;
                                bool hasTestId = false;
                                for (int p = 0; p < method.Parameters.Length; p++)
                                {
                                    string pName = method.Parameters[p].Name;
                                    if (string.Equals(pName, "ariaLabel", StringComparison.Ordinal))
                                    {
                                        hasAriaLabel = true;
                                    }
                                    else if (string.Equals(pName, "testId", StringComparison.Ordinal))
                                    {
                                        hasTestId = true;
                                    }
                                }

                                if (hasAriaLabel && hasTestId)
                                {
                                    hasImageAriaApi = true;
                                }
                            }
                        }
                    }

                    foreach (ISymbol member in builderSym.GetMembers("OpenOverlay"))
                    {
                        if (member is IMethodSymbol method && method.Parameters.Length >= 10)
                        {
                            hasExtendedOverlay = true;
                            break;
                        }
                    }
                }

                bool hasDomParityApi = builderSym is not null &&
                    hasExtendedOverlay &&
                    !builderSym.GetMembers("Tree").IsEmpty &&
                    !builderSym.GetMembers("BeginVirtualize").IsEmpty &&
                    !builderSym.GetMembers("OpenScrollView").IsEmpty &&
                    !builderSym.GetMembers("OpenRichText").IsEmpty &&
                    !builderSym.GetMembers("OpenSelectionArea").IsEmpty &&
                    !builderSym.GetMembers("BeginDraggable").IsEmpty &&
                    !builderSym.GetMembers("BeginDropTarget").IsEmpty &&
                    !builderSym.GetMembers("SetNodeEventMask").IsEmpty;

                bool hasCanvas2DApi = builderSym is not null &&
                    !builderSym.GetMembers("BeginCanvas2D").IsEmpty &&
                    !builderSym.GetMembers("CommitCanvas2D").IsEmpty;

                bool hasSystemMaterialApi = builderSym is not null &&
                    !builderSym.GetMembers("OpenSystemMaterial").IsEmpty &&
                    !builderSym.GetMembers("CloseSystemMaterial").IsEmpty;

                return new WebEmissionCapabilities(
                    true,
                    hasCssReg,
                    hasAssetReg,
                    hasChildClassHint,
                    hasIconAssetApi,
                    hasImageFocalZoomApi,
                    hasDomParityApi,
                    hasCanvas2DApi,
                    hasImageAriaApi,
                    hasSystemMaterialApi);
            });

        IncrementalValueProvider<(string? RootNamespace, string? EffectivePackageId)> webProjectIdentity = projectOptions
            .Combine(assemblyNameProvider)
            .Select(static (pair, _) => (
                pair.Left.RootNamespace,
                pair.Left.PackageId ?? pair.Right));

        // Read-only Styles/*.ravia.css public class catalog for direct Razor Class="..." binding (zero duplicate stylesheet diagnostics).
        IncrementalValueProvider<string?> stylesheetProjectDir = projectOptions
            .Select(static (opts, _) => opts.ProjectDir);
        IncrementalValueProvider<CustomThemeModel> stylesheetThemeContext = customTheme
            .Select(static (t, _) => t.WithoutDiagnostics());

        IncrementalValueProvider<StylesheetPublicClassCatalog> stylesheetPublicClasses = context.AdditionalTextsProvider
            .Where(static text => !string.IsNullOrEmpty(text.Path) && text.Path.EndsWith(".ravia.css", StringComparison.OrdinalIgnoreCase))
            .Select(static (text, ct) => new StylesheetSourceFile(
                text.Path,
                RaviaStylesheetGenerator.ExtractSystemName(text.Path),
                text.GetText(ct)?.ToString() ?? string.Empty))
            .Collect()
            .Combine(stylesheetProjectDir.Combine(stylesheetThemeContext))
            .Select(static (pair, _) =>
            {
                ImmutableArray<StylesheetSourceFile> all = pair.Left;
                if (all.IsDefaultOrEmpty)
                {
                    return StylesheetPublicClassCatalog.Empty;
                }

                string? projectDir = pair.Right.Left;
                var rootStyles = new List<StylesheetSourceFile>(all.Length);
                for (int i = 0; i < all.Length; i++)
                {
                    if (RaviaStylesheetGenerator.IsProjectRootStylesheetFile(all[i].Path, projectDir))
                    {
                        rootStyles.Add(all[i]);
                    }
                }

                return rootStyles.Count == 0
                    ? StylesheetPublicClassCatalog.Empty
                    : StylesheetPublicClassCatalog.Build(EquatableArray<StylesheetSourceFile>.FromList(rootStyles), pair.Right.Right);
            })
            .WithTrackingName("RaviaRazor.StylesheetPublicClasses");

        IncrementalValuesProvider<GeneratedRazorResult> generated = mergedComponentFiles
            .Combine(projectOptions
                .Combine(partialMethods)
                .Combine(componentMetadata)
                .Combine(assetPackages.Combine(customTheme))
                .Combine(webCapabilities.Combine(assemblyNameProvider))
                .Combine(stylesheetPublicClasses))
            .Select(static (pair, _) =>
            {
                RazorDocumentModel parsed = pair.Left;
                ProjectOptionsModel opts = pair.Right.Left.Left.Left.Left.Left;
                EquatableArray<PartialMethodSignature> methods = pair.Right.Left.Left.Left.Left.Right;
                ComponentMetadataTable metadata = pair.Right.Left.Left.Left.Right;
                AssetPackageTable pkgs = pair.Right.Left.Left.Right.Left;
                CustomThemeModel theme = pair.Right.Left.Left.Right.Right;
                WebEmissionCapabilities caps = pair.Right.Left.Right.Left;
                string? effectivePkg = opts.PackageId ?? pair.Right.Left.Right.Right;
                StylesheetPublicClassCatalog pubClasses = pair.Right.Right;
                return RazorCodeEmitter.Emit(parsed, opts.Assets, methods, metadata, pkgs, theme, caps, effectivePkg, pubClasses);
            })
            .WithTrackingName("RaviaRazorEmit");

        context.RegisterSourceOutput(generated, static (spc, result) =>
        {
            for (int i = 0; i < result.Diagnostics.Length; i++)
            {
                RazorDiagnosticInfo info = result.Diagnostics[i];
                DiagnosticDescriptor descriptor = RaviaDiagnostics.Resolve(info.Id);
                Location location = info.Span.ToLocation(result.FilePath);
                Diagnostic diag = info.Arg1 is null
                    ? Diagnostic.Create(descriptor, location, info.Arg0)
                    : Diagnostic.Create(descriptor, location, info.Arg0, info.Arg1);
                spc.ReportDiagnostic(diag);
            }

            if (result.SourceText is not null)
            {
                spc.AddSource(result.HintName, result.SourceText);
            }
        });

        // Compile-time zero-Node tree-shaken Web CSS emission (span-free folded EquatableArray for Roslyn caching).
        IncrementalValueProvider<EquatableArray<string>> foldedWebCssTokens = mergedComponentFiles
            .Select(static (doc, _) => WebCssTokenCollector.CollectFromDocument(doc))
            .Collect()
            .Select(static (docs, _) => WebCssTokenCollector.MergeProjectTokens(docs));

        IncrementalValueProvider<string?> generatedWebCssSource = foldedWebCssTokens
            .Combine(customTheme)
            .Combine(fontPackages)
            .Combine(webProjectIdentity)
            .Combine(webCapabilities)
            .Select(static (pair, _) =>
            {
                WebEmissionCapabilities caps = pair.Right;
                if (!caps.EmitWeb)
                {
                    return null;
                }

                EquatableArray<string> tokens = pair.Left.Left.Left.Left;
                CustomThemeModel theme = pair.Left.Left.Left.Right;
                FontPackageTable fonts = pair.Left.Left.Right;
                (string? rootNs, string? effectivePkg) = pair.Left.Right;
                return WebCssStylesheetEmitter.EmitSource(rootNs, effectivePkg, caps.HasCssRegistry, tokens, theme, fonts);
            })
            .WithTrackingName("RaviaWebCssEmit");

        context.RegisterSourceOutput(generatedWebCssSource, static (spc, cssSource) =>
        {
            if (cssSource is not null)
            {
                spc.AddSource(WebCssStylesheetEmitter.HintName, cssSource);
            }
        });

        // Compile-time zero-reflection Web asset/font registry bootstrap (0 files emitted when Ravia.Web unreferenced).
        IncrementalValueProvider<string?> generatedWebAssetBootstrap = assetPackages
            .Combine(fontPackages)
            .Combine(webProjectIdentity)
            .Combine(webCapabilities)
            .Select(static (pair, _) =>
            {
                WebEmissionCapabilities caps = pair.Right;
                if (!caps.EmitWeb || !caps.HasAssetRegistry)
                {
                    return null;
                }

                AssetPackageTable assets = pair.Left.Left.Left;
                FontPackageTable fonts = pair.Left.Left.Right;
                string? effectivePkg = pair.Left.Right.EffectivePackageId;
                return WebAssetBootstrapEmitter.Emit(effectivePkg, assets, fonts);
            })
            .WithTrackingName("RaviaWebAssetEmit");

        context.RegisterSourceOutput(generatedWebAssetBootstrap, static (spc, bootstrapSource) =>
        {
            if (bootstrapSource is not null)
            {
                spc.AddSource(WebAssetBootstrapEmitter.HintName, bootstrapSource);
            }
        });

        IncrementalValuesProvider<CSharpPreviewCandidate> csharpPreviewCandidates = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                fullyQualifiedMetadataName: RaviaPreviewDiscovery.PreviewAttributeMetadataName,
                predicate: static (node, _) => node is ClassDeclarationSyntax or MethodDeclarationSyntax,
                transform: static (ctx, _) => RaviaPreviewDiscovery.ExtractCSharpCandidate(ctx))
            .Where(static candidate => candidate.HasValue)
            .Select(static (candidate, _) => candidate!.Value);

        IncrementalValueProvider<PreviewDiscoveryResult> previewDiscovery = context.CompilationProvider
            .Combine(csharpPreviewCandidates.Collect().Combine(mergedComponentFiles.Collect()))
            .Select(static (pair, ct) => RaviaPreviewDiscovery.Resolve(
                pair.Left,
                pair.Right.Left,
                pair.Right.Right,
                ct));

        context.RegisterSourceOutput(previewDiscovery, static (spc, discovery) =>
        {
            for (int i = 0; i < discovery.Diagnostics.Length; i++)
            {
                PreviewDiagnosticModel info = discovery.Diagnostics[i];
                Location loc = string.IsNullOrEmpty(info.FilePath)
                    ? Location.None
                    : info.Span.ToLocation(info.FilePath);
                spc.ReportDiagnostic(Diagnostic.Create(
                    RaviaDiagnostics.InvalidRaviaPreview,
                    loc,
                    info.TargetDisplay,
                    info.Message));
            }

            string? previewSource = RaviaPreviewEmitter.Emit(discovery.Previews);
            if (previewSource is not null)
            {
                spc.AddSource(RaviaPreviewEmitter.HintName, previewSource);
            }
        });

        // Compile-time @page typed router (span-free input so markup edits above @code stay Cached/Unchanged).
        IncrementalValueProvider<(string? ExplicitRoutesNs, string? RootNs)> routeOptions = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
            {
                provider.GlobalOptions.TryGetValue("build_property.RaviaRoutesNamespace", out string? routesNs);
                provider.GlobalOptions.TryGetValue("build_property.RootNamespace", out string? rootNs);
                return (routesNs, rootNs);
            });

        IncrementalValuesProvider<PageComponentInput> pageInputs = mergedComponentFiles
            .Where(static doc => !doc.Pages.IsEmpty)
            .Select(static (doc, _) => PageComponentInput.FromDocument(doc));

        IncrementalValueProvider<RouteCompilationModel> routeModel = context.CompilationProvider
            .Combine(pageInputs.Collect().Combine(routeOptions))
            .Select(static (pair, ct) => RouteDiscovery.Discover(
                pair.Left,
                ToEquatableArray(pair.Right.Left),
                pair.Right.Right.ExplicitRoutesNs,
                pair.Right.Right.RootNs,
                ct))
            .WithTrackingName("RaviaRouteEmit");

        context.RegisterSourceOutput(routeModel, static (spc, model) =>
        {
            string? routeSource = RaviaRouteEmitter.Emit(model);
            if (routeSource is not null)
            {
                spc.AddSource(RaviaRouteEmitter.HintName, routeSource);
            }
        });

        IncrementalValuesProvider<PageDocumentSpans> pageSpans = mergedComponentFiles
            .Where(static doc => !doc.Pages.IsEmpty)
            .Select(static (doc, _) => PageDocumentSpans.FromDocument(doc));

        context.RegisterSourceOutput(
            routeModel.Select(static (m, _) => m.Diagnostics).Combine(pageSpans.Collect()),
            static (spc, pair) =>
            {
                EquatableArray<RouteDiagnosticModel> diags = pair.Left;
                if (diags.IsEmpty)
                {
                    return;
                }

                ImmutableArray<PageDocumentSpans> spanDocs = pair.Right;
                for (int i = 0; i < diags.Length; i++)
                {
                    RouteDiagnosticModel d = diags[i];
                    Location loc = ResolveRouteDiagnosticLocation(d, spanDocs);
                    DiagnosticDescriptor desc = RaviaDiagnostics.Resolve(d.DiagnosticId);
                    spc.ReportDiagnostic(Diagnostic.Create(desc, loc, d.Subject, d.Message));
                }
            });
    }

    internal static bool IsRaviaMarkupFile(string path) =>
        path.EndsWith(".ravia", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase);

    internal static bool IsThemeCandidateFile(string path)
    {
        string fileName = Path.GetFileName(path);
        return string.Equals(fileName, "ravia.theme.json", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "ravia.theme.css", StringComparison.OrdinalIgnoreCase);
    }

    private static EquatableArray<T> ToEquatableArray<T>(ImmutableArray<T> arr)
        where T : IEquatable<T>
    {
        if (arr.IsDefaultOrEmpty)
        {
            return EquatableArray<T>.Empty;
        }

        var list = new List<T>(arr.Length);
        for (int i = 0; i < arr.Length; i++)
        {
            list.Add(arr[i]);
        }

        return EquatableArray<T>.FromList(list);
    }

    private static EquatableArray<string> ParseAssetManifest(string? manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest))
        {
            return EquatableArray<string>.Empty;
        }

        string[] parts = manifest!.Split('|', ';');
        var list = new List<string>(parts.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < parts.Length; i++)
        {
            string normalized = RazorCodeEmitter.NormalizeAssetPath(parts[i].Trim());
            if (normalized.Length > 0 && seen.Add(normalized))
            {
                list.Add(normalized);
            }
        }

        list.Sort(StringComparer.Ordinal);
        return EquatableArray<string>.FromList(list);
    }

    internal static EquatableArray<string> ParseGlobalUsings(string? rawUsings)
    {
        if (string.IsNullOrWhiteSpace(rawUsings))
        {
            return EquatableArray<string>.Empty;
        }

        string[] parts = rawUsings!.Split('|', ';');
        var list = new List<string>(parts.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < parts.Length; i++)
        {
            string trimmed = parts[i].Trim();
            if (trimmed.Length > 0 && seen.Add(trimmed))
            {
                list.Add(trimmed);
            }
        }

        return EquatableArray<string>.FromList(list);
    }

    private readonly struct ProjectOptionsModel : IEquatable<ProjectOptionsModel>
    {
        public readonly string? RootNamespace;
        public readonly string? ProjectDir;
        public readonly EquatableArray<string> Assets;
        public readonly ParsedFontManifest Fonts;
        public readonly EquatableArray<string> GlobalUsings;
        public readonly string? PackageId;

        public ProjectOptionsModel(
            string? rootNamespace,
            string? projectDir,
            EquatableArray<string> assets,
            ParsedFontManifest fonts,
            EquatableArray<string> globalUsings,
            string? packageId)
        {
            RootNamespace = rootNamespace;
            ProjectDir = projectDir;
            Assets = assets;
            Fonts = fonts;
            GlobalUsings = globalUsings;
            PackageId = packageId;
        }

        public bool Equals(ProjectOptionsModel other) =>
            string.Equals(RootNamespace, other.RootNamespace, StringComparison.Ordinal) &&
            string.Equals(ProjectDir, other.ProjectDir, StringComparison.Ordinal) &&
            Assets.Equals(other.Assets) &&
            Fonts.Equals(other.Fonts) &&
            GlobalUsings.Equals(other.GlobalUsings) &&
            string.Equals(PackageId, other.PackageId, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is ProjectOptionsModel other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = RootNamespace is null ? 0 : StringComparer.Ordinal.GetHashCode(RootNamespace);
                h = (h * 397) ^ (ProjectDir is null ? 0 : StringComparer.Ordinal.GetHashCode(ProjectDir));
                h = (h * 397) ^ Assets.GetHashCode();
                h = (h * 397) ^ Fonts.GetHashCode();
                h = (h * 397) ^ GlobalUsings.GetHashCode();
                h = (h * 397) ^ (PackageId is null ? 0 : StringComparer.Ordinal.GetHashCode(PackageId));
                return h;
            }
        }
    }

    private readonly struct RazorSourceFile : IEquatable<RazorSourceFile>
    {
        public readonly string Path;
        public readonly string Content;

        public RazorSourceFile(string path, string content)
        {
            Path = path;
            Content = content;
        }

        public bool Equals(RazorSourceFile other) =>
            string.Equals(Path, other.Path, StringComparison.Ordinal) &&
            string.Equals(Content, other.Content, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is RazorSourceFile other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return (StringComparer.Ordinal.GetHashCode(Path) * 397) ^ StringComparer.Ordinal.GetHashCode(Content);
            }
        }
    }

    private static Location ResolveRouteDiagnosticLocation(
        RouteDiagnosticModel diag,
        ImmutableArray<PageDocumentSpans> spanDocs)
    {
        if (string.IsNullOrEmpty(diag.FilePath))
        {
            return Location.None;
        }

        if (diag.AnchorKind == RouteDiagnosticAnchorKind.ExplicitSpan && diag.ExplicitSpan.Length > 0)
        {
            return diag.ExplicitSpan.ToLocation(diag.FilePath);
        }

        for (int i = 0; i < spanDocs.Length; i++)
        {
            PageDocumentSpans doc = spanDocs[i];
            if (!string.Equals(doc.FilePath, diag.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (diag.AnchorKind == RouteDiagnosticAnchorKind.PageDirective &&
                (uint)diag.AnchorIndex < (uint)doc.PageSpans.Length)
            {
                return doc.PageSpans[diag.AnchorIndex].ToLocation(diag.FilePath);
            }

            if (diag.AnchorKind == RouteDiagnosticAnchorKind.AttributeDirective &&
                (uint)diag.AnchorIndex < (uint)doc.AttributeSpans.Length)
            {
                return doc.AttributeSpans[diag.AnchorIndex].ToLocation(diag.FilePath);
            }

            if (diag.AnchorKind == RouteDiagnosticAnchorKind.CodeProperty && !doc.CodeBlockSpans.IsEmpty)
            {
                return doc.CodeBlockSpans[0].ToLocation(diag.FilePath);
            }

            if (!doc.PageSpans.IsEmpty)
            {
                return doc.PageSpans[0].ToLocation(diag.FilePath);
            }
        }

        return new SourceSpan(0, 1, 1, 1).ToLocation(diag.FilePath);
    }

    private readonly struct PageDocumentSpans : IEquatable<PageDocumentSpans>
    {
        public readonly string FilePath;
        public readonly EquatableArray<SourceSpan> PageSpans;
        public readonly EquatableArray<SourceSpan> AttributeSpans;
        public readonly EquatableArray<SourceSpan> CodeBlockSpans;

        public PageDocumentSpans(
            string filePath,
            EquatableArray<SourceSpan> pageSpans,
            EquatableArray<SourceSpan> attributeSpans,
            EquatableArray<SourceSpan> codeBlockSpans)
        {
            FilePath = filePath;
            PageSpans = pageSpans;
            AttributeSpans = attributeSpans;
            CodeBlockSpans = codeBlockSpans;
        }

        public static PageDocumentSpans FromDocument(RazorDocumentModel doc)
        {
            var pages = new List<SourceSpan>(doc.Pages.Length);
            for (int i = 0; i < doc.Pages.Length; i++)
            {
                pages.Add(doc.Pages[i].TemplateSpan.Length > 0 ? doc.Pages[i].TemplateSpan : doc.Pages[i].Span);
            }

            var attrs = new List<SourceSpan>(doc.Attributes.Length);
            for (int i = 0; i < doc.Attributes.Length; i++)
            {
                attrs.Add(doc.Attributes[i].Span);
            }

            var code = new List<SourceSpan>(doc.CodeBlocks.Length);
            for (int i = 0; i < doc.CodeBlocks.Length; i++)
            {
                code.Add(new SourceSpan(doc.CodeBlocks[i].StartOffset, 1, Math.Max(1, doc.CodeBlocks[i].StartLine), 1));
            }

            return new PageDocumentSpans(
                doc.FilePath,
                EquatableArray<SourceSpan>.FromList(pages),
                EquatableArray<SourceSpan>.FromList(attrs),
                EquatableArray<SourceSpan>.FromList(code));
        }

        public bool Equals(PageDocumentSpans other) =>
            string.Equals(FilePath, other.FilePath, StringComparison.Ordinal) &&
            PageSpans.Equals(other.PageSpans) &&
            AttributeSpans.Equals(other.AttributeSpans) &&
            CodeBlockSpans.Equals(other.CodeBlockSpans);

        public override bool Equals(object? obj) => obj is PageDocumentSpans other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = StringComparer.Ordinal.GetHashCode(FilePath);
                h = (h * 397) ^ PageSpans.GetHashCode();
                h = (h * 397) ^ AttributeSpans.GetHashCode();
                h = (h * 397) ^ CodeBlockSpans.GetHashCode();
                return h;
            }
        }
    }
}
