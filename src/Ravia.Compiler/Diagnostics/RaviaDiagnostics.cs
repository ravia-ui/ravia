using Microsoft.CodeAnalysis;

namespace Ravia.Compiler.Diagnostics;

internal static class RaviaDiagnostics
{
    private const string RazorCategory = "Ravia.Razor";
    private const string TailwindCategory = "Ravia.Tailwind";
    private const string EventsCategory = "Ravia.Events";
    private const string AssetsCategory = "Ravia.Assets";
    private const string MotionCategory = "Ravia.Motion";
    private const string DiCategory = "Ravia.DI";
    private const string LocalizationCategory = "Ravia.Localization";
    private const string RoutingCategory = "Ravia.Routing";
    private const string NativeModuleCategory = "Ravia.NativeModule";
    private const string StylingCategory = "Ravia.Styling";

    public static readonly DiagnosticDescriptor RawHtmlForbidden = new(
        id: "RAV001",
        title: "Raw HTML tag forbidden in portable Ravia .razor view",
        messageFormat: "Raw HTML tag '<{0}>' is not allowed in portable Ravia .razor views; use Ravia primitive {1} instead",
        category: RazorCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor JsRuntimeForbidden = new(
        id: "RAV002",
        title: "IJSRuntime forbidden in portable Ravia .razor view",
        messageFormat: "'{0}' is not allowed in portable Ravia .razor views because Ravia.Gpu has no browser JS runtime",
        category: RazorCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor SyntaxError = new(
        id: "RAV003",
        title: "Invalid Ravia .razor syntax",
        messageFormat: "{0}",
        category: RazorCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedAttributeOrClass = new(
        id: "RAV004",
        title: "Unsupported attribute or dynamic Class expression",
        messageFormat: "{0}",
        category: RazorCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor ReservedFuturePrimitive = new(
        id: "RAV005",
        title: "Reserved Ravia primitive not yet implemented in this milestone",
        messageFormat: "Ravia primitive '<{0}>' is reserved for a later milestone ({1}) and is not yet available",
        category: RazorCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnknownTailwindToken = new(
        id: "RAV010",
        title: "Unknown Tailwind utility token",
        messageFormat: "Unknown Tailwind utility token '{0}'{1}",
        category: TailwindCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedTailwindVariant = new(
        id: "RAV011",
        title: "Unsupported Tailwind responsive or state variant prefix",
        messageFormat: "Unsupported Tailwind variant prefix '{0}:' (supported prefixes: optional responsive 'sm:'/'md:'/'lg:'/'xl:' followed by optional state 'hover:'/'focus:'/'active:')",
        category: TailwindCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MalformedTailwindValue = new(
        id: "RAV012",
        title: "Malformed Tailwind arbitrary value or color",
        messageFormat: "Malformed Tailwind token '{0}': {1}",
        category: TailwindCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidEventHandler = new(
        id: "RAV020",
        title: "Invalid or anonymous event handler binding",
        messageFormat: "Invalid event binding '{0}' on '{1}': bind a method name ('Handler' or 'Handler(e)') rather than an anonymous lambda so Hot Reload stays rude-edit-free",
        category: EventsCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MissingEmbeddedAsset = new(
        id: "RAV021",
        title: "Embedded asset not found in <RaviaAsset> items or referenced RaviaAssetPackage",
        messageFormat: "Embedded asset '{0}' was not found in '<RaviaAsset>' items or referenced Ravia asset packages{1}; declare it via '<RaviaAsset Include=\"...\" />' in your .csproj, reference the owning library package, or prefix with 'file://' for an external filesystem path",
        category: AssetsCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidFragmentSlot = new(
        id: "RAV024",
        title: "Invalid or ambiguous RenderFragment slot usage",
        messageFormat: "Invalid fragment slot on '<{0}>': {1}",
        category: RazorCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InteractiveVariantOnCustomComponent = new(
        id: "RAV025",
        title: "Interactive Tailwind variant not supported on custom component Class",
        messageFormat: "Custom component '<{0}>' cannot use interactive Tailwind variants ('hover:', 'focus:', 'active:') in 'Class'; apply state variants to interactive primitives inside the component instead",
        category: TailwindCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MissingStyleOverrideParameter = new(
        id: "RAV026",
        title: "Custom component does not declare [Parameter] StyleOverride Style",
        messageFormat: "Custom component '<{0}>' does not declare '[Parameter] public StyleOverride Style {{ get; set; }}' required to accept a compile-time Tailwind 'Class' attribute",
        category: TailwindCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidTwoWayBinding = new(
        id: "RAV027",
        title: "Invalid @bind two-way binding declaration or target",
        messageFormat: "Invalid two-way binding '{0}' on '<{1}>'",
        category: RazorCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedKeyedEventLambda = new(
        id: "RAV028",
        title: "Unsupported captured-key event lambda shape",
        messageFormat: "Unsupported event lambda '{0}' on '{1}': use a 1-to-3 argument call '() => Method(arg1[, arg2[, arg3]])', '(e) => Method(arg1[, arg2[, arg3]], e)', '() => Member.Method(...)', or '(e) => Member.Method(..., e)' targeting an unambiguous synchronous method",
        category: EventsCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MotionTokenOnCustomComponent = new(
        id: "RAV029",
        title: "Motion directive not supported on custom component Class",
        messageFormat: "Custom component '<{0}>' cannot use Tailwind motion directives ('transition*', 'duration-*', 'ease-*', 'animate-*') in 'Class'; apply motion directives directly to primitive elements inside the component instead",
        category: TailwindCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidRaviaPreview = new(
        id: "RAV030",
        title: "Invalid [RaviaPreview] declaration",
        messageFormat: "Invalid [RaviaPreview] on '{0}': {1}",
        category: RazorCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor AmbiguousDiConstructor = new(
        id: "RAV031",
        title: "Ambiguous constructor for compile-time component DI",
        messageFormat: "Component '<{0}>' has {1}; mark the single DI constructor with '[RaviaActivator]'",
        category: DiCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedDiConstructorParameter = new(
        id: "RAV032",
        title: "Unsupported parameter modifier on DI component constructor",
        messageFormat: "Component '<{0}>' DI constructor parameter '{1}' uses an unsupported modifier (ref, out, in, or params)",
        category: DiCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidInjectDeclaration = new(
        id: "RAV033",
        title: "Invalid, duplicate, or inaccessible @inject / [Inject] declaration",
        messageFormat: "Invalid dependency injection declaration '{0}': {1}",
        category: DiCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidCustomTheme = new(
        id: "RAV034",
        title: "Invalid custom theme definition",
        messageFormat: "Invalid custom theme '{0}': {1}",
        category: TailwindCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidRaviaFont = new(
        id: "RAV035",
        title: "Invalid <RaviaFont> MSBuild declaration",
        messageFormat: "Invalid <RaviaFont> entry '{0}': {1}",
        category: AssetsCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidRichTextUsage = new(
        id: "RAV036",
        title: "Invalid <RichText> or <Span> markup or utility usage",
        messageFormat: "Invalid <RichText>/<Span> usage '{0}': {1}",
        category: RazorCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MissingKeyForLayoutTransition = new(
        id: "RAV037",
        title: "'transition-layout' inside a loop requires an explicit '@key'",
        messageFormat: "'transition-layout' on '<{0}>' inside a loop requires an explicit '@key' attribute so FLIP can track each item's identity across reorders",
        category: MotionCategory,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MalformedLocalizationCatalog = new(
        id: "RAV040",
        title: "Malformed localization catalog or invalid locale/key",
        messageFormat: "Invalid localization entry '{0}': {1}",
        category: LocalizationCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MissingLocalizationKey = new(
        id: "RAV041",
        title: "Missing localization key in non-template locale",
        messageFormat: "Localization key '{0}' is missing in locale '{1}'; falling back to parent/template locale",
        category: LocalizationCategory,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor LocalizationPlaceholderMismatch = new(
        id: "RAV042",
        title: "Localization placeholder mismatch between template and translated locale",
        messageFormat: "Localization placeholder mismatch in '{0}': {1}",
        category: LocalizationCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidIcuMessageSyntax = new(
        id: "RAV043",
        title: "Invalid ICU MessageFormat syntax",
        messageFormat: "Invalid ICU MessageFormat in localization key '{0}': {1}",
        category: LocalizationCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DuplicateLocalizationEntry = new(
        id: "RAV044",
        title: "Duplicate localization key, locale, catalog, or C# member collision",
        messageFormat: "Duplicate or colliding localization symbol '{0}': {1}",
        category: LocalizationCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidLocalizationPlaceholderFormat = new(
        id: "RAV045",
        title: "Unsupported localization placeholder type or format specifier",
        messageFormat: "Invalid localization placeholder '{0}': {1}",
        category: LocalizationCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidTypeParamDirective = new(
        id: "RAV046",
        title: "Invalid or unsupported @typeparam directive",
        messageFormat: "Invalid '@typeparam' directive '{0}': {1}",
        category: RazorCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor GenericComponentTypeInferenceFailed = new(
        id: "RAV047",
        title: "Unable to infer generic type argument(s) for component",
        messageFormat: "Cannot infer generic type argument(s) for '<{0}>': {1}",
        category: RazorCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidInheritsDirective = new(
        id: "RAV048",
        title: "Invalid @inherits base component directive",
        messageFormat: "Invalid '@inherits' directive '{0}': {1}",
        category: RazorCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidRefAttribute = new(
        id: "RAV049",
        title: "Invalid @ref component reference attribute",
        messageFormat: "Invalid '@ref' attribute on '<{0}>': {1}",
        category: RazorCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidPageRoute = new(
        id: "RAV061",
        title: "Invalid @page route or navigation literal",
        messageFormat: "Invalid @page route or navigation literal '{0}': {1}",
        category: RoutingCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidVisualFxToken = new(
        id: "RAV069",
        title: "Invalid visual-FX Tailwind token or <SystemMaterial> attribute",
        messageFormat: "Invalid visual-FX token or <SystemMaterial> attribute '{0}': {1}",
        category: TailwindCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidNativeModuleClass = new(
        id: "RAV070",
        title: "Invalid [RaviaNativeModule] type declaration",
        messageFormat: "Invalid [RaviaNativeModule] type '{0}': {1}",
        category: NativeModuleCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NativeModuleRequiresUnsafe = new(
        id: "RAV071",
        title: "[RaviaNativeModule] requires AllowUnsafeBlocks",
        messageFormat: "[RaviaNativeModule] '{0}' requires '<AllowUnsafeBlocks>true</AllowUnsafeBlocks>' to emit zero-GC unmanaged FFI marshaling and [UnmanagedCallersOnly] trampolines",
        category: NativeModuleCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedNativeModuleType = new(
        id: "RAV072",
        title: "Unsupported type in [RaviaNativeMethod] or [RaviaNativeEvent]",
        messageFormat: "Unsupported native module type '{0}' on '{1}': {2}",
        category: NativeModuleCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DuplicateNativeModuleEntryPoint = new(
        id: "RAV073",
        title: "Duplicate native entry point or JNI signature in [RaviaNativeModule]",
        messageFormat: "Duplicate native entry point '{0}' in module '{1}': {2}",
        category: NativeModuleCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidNativeModuleConfiguration = new(
        id: "RAV074",
        title: "Invalid [RaviaNativeModule] configuration or event signature",
        messageFormat: "Invalid native module configuration on '{0}': {1}",
        category: NativeModuleCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NonPartialNativeModuleMember = new(
        id: "RAV075",
        title: "[RaviaNativeMethod] or [RaviaNativeEvent] member must be a non-static partial method",
        messageFormat: "Native module member '{0}': {1}",
        category: NativeModuleCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor AmbiguousModelAsset = new(
        "RAV080", "Ambiguous model asset",
        "Model resolver found a duplicate package or logical resource '{0}'",
        AssetsCategory, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor SyncNativeMethodCancellationToken = new(
        id: "RAV076",
        title: "Synchronous [RaviaNativeMethod] declares a CancellationToken",
        messageFormat: "Synchronous [RaviaNativeMethod] '{0}' declares a CancellationToken parameter that cannot cancel an in-flight native call; return ValueTask or ValueTask<T> for cooperative async cancellation",
        category: NativeModuleCategory,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidStylesheetSyntax = new(
        id: "RAV090",
        title: "Invalid .ravia.css stylesheet syntax or unsupported selector",
        messageFormat: "Invalid stylesheet syntax '{0}': {1}",
        category: StylingCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidStylePropertyOrUnit = new(
        id: "RAV091",
        title: "Unknown style property or invalid value/unit in .ravia.css",
        messageFormat: "Invalid style property '{0}': {1}",
        category: StylingCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidThemeNonColorToken = new(
        id: "RAV092",
        title: "Invalid non-color @theme token declaration, unit, kind, or alias cycle",
        messageFormat: "Invalid @theme token '{0}': {1}",
        category: StylingCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DuplicateDesignSystemOrClassCollision = new(
        id: "RAV093",
        title: "Duplicate normalized design system name or utility/class collision",
        messageFormat: "Conflicting design system or class '{0}': {1}",
        category: StylingCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnknownOrAmbiguousStyleTarget = new(
        id: "RAV094",
        title: "Unknown or ambiguous stylesheet component target or library alias",
        messageFormat: "Invalid style target '{0}': {1}",
        category: StylingCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnknownStylePart = new(
        id: "RAV095",
        title: "Unknown or unpublished component @part in stylesheet",
        messageFormat: "Unknown style part '{0}': {1}",
        category: StylingCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor MissingPublicStyleSymbol = new(
        id: "RAV096",
        title: "Public class, variant, or scope missing from a switchable design system",
        messageFormat: "Incomplete design system coverage for '{0}': {1}",
        category: StylingCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor CyclicStyleApplyHelper = new(
        id: "RAV097",
        title: "Cyclic @apply helper class reference in .ravia.css",
        messageFormat: "Cyclic @apply reference '{0}': {1}",
        category: StylingCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidStyleSelectorUsage = new(
        id: "RAV098",
        title: "Invalid Unstyled, Variant, or StyleVariant combination on component markup",
        messageFormat: "Invalid style selector usage on '{0}': {1}",
        category: StylingCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor StyleIdentityHashCollision = new(
        id: "RAV099",
        title: "Style identity hash collision across targets, parts, scopes, variants, or classes",
        messageFormat: "Style identity hash collision for '{0}': {1}",
        category: StylingCategory,
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static DiagnosticDescriptor Resolve(string id) => id switch
    {
        "RAV001" => RawHtmlForbidden,
        "RAV002" => JsRuntimeForbidden,
        "RAV003" => SyntaxError,
        "RAV004" => UnsupportedAttributeOrClass,
        "RAV005" => ReservedFuturePrimitive,
        "RAV010" => UnknownTailwindToken,
        "RAV011" => UnsupportedTailwindVariant,
        "RAV012" => MalformedTailwindValue,
        "RAV020" => InvalidEventHandler,
        "RAV021" => MissingEmbeddedAsset,
        "RAV024" => InvalidFragmentSlot,
        "RAV025" => InteractiveVariantOnCustomComponent,
        "RAV026" => MissingStyleOverrideParameter,
        "RAV027" => InvalidTwoWayBinding,
        "RAV028" => UnsupportedKeyedEventLambda,
        "RAV029" => MotionTokenOnCustomComponent,
        "RAV030" => InvalidRaviaPreview,
        "RAV031" => AmbiguousDiConstructor,
        "RAV032" => UnsupportedDiConstructorParameter,
        "RAV033" => InvalidInjectDeclaration,
        "RAV034" => InvalidCustomTheme,
        "RAV035" => InvalidRaviaFont,
        "RAV036" => InvalidRichTextUsage,
        "RAV037" => MissingKeyForLayoutTransition,
        "RAV040" => MalformedLocalizationCatalog,
        "RAV041" => MissingLocalizationKey,
        "RAV042" => LocalizationPlaceholderMismatch,
        "RAV043" => InvalidIcuMessageSyntax,
        "RAV044" => DuplicateLocalizationEntry,
        "RAV045" => InvalidLocalizationPlaceholderFormat,
        "RAV046" => InvalidTypeParamDirective,
        "RAV047" => GenericComponentTypeInferenceFailed,
        "RAV048" => InvalidInheritsDirective,
        "RAV049" => InvalidRefAttribute,
        "RAV061" => InvalidPageRoute,
        "RAV069" => InvalidVisualFxToken,
        "RAV070" => InvalidNativeModuleClass,
        "RAV071" => NativeModuleRequiresUnsafe,
        "RAV072" => UnsupportedNativeModuleType,
        "RAV073" => DuplicateNativeModuleEntryPoint,
        "RAV074" => InvalidNativeModuleConfiguration,
        "RAV075" => NonPartialNativeModuleMember,
        "RAV080" => AmbiguousModelAsset,
        "RAV076" => SyncNativeMethodCancellationToken,
        "RAV090" => InvalidStylesheetSyntax,
        "RAV091" => InvalidStylePropertyOrUnit,
        "RAV092" => InvalidThemeNonColorToken,
        "RAV093" => DuplicateDesignSystemOrClassCollision,
        "RAV094" => UnknownOrAmbiguousStyleTarget,
        "RAV095" => UnknownStylePart,
        "RAV096" => MissingPublicStyleSymbol,
        "RAV097" => CyclicStyleApplyHelper,
        "RAV098" => InvalidStyleSelectorUsage,
        "RAV099" => StyleIdentityHashCollision,
        _ => SyntaxError,
    };
}
