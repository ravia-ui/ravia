; Unshipped analyzer releases
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
RAV001 | Ravia.Razor | Error | Raw HTML tag forbidden in portable Ravia .razor views
RAV002 | Ravia.Razor | Error | IJSRuntime / browser JS interop forbidden in portable Ravia .razor views
RAV003 | Ravia.Razor | Error | Syntax error or disallowed bare text in Ravia .razor component
RAV004 | Ravia.Razor | Error | Unsupported attribute or non-statically-compilable Class expression
RAV005 | Ravia.Razor | Error | Reserved future-milestone Ravia primitive not yet implemented in M1
RAV010 | Ravia.Tailwind | Error | Unknown Tailwind utility token
RAV011 | Ravia.Tailwind | Error | Unsupported Tailwind state variant prefix
RAV012 | Ravia.Tailwind | Error | Malformed Tailwind arbitrary value or hex color token
RAV020 | Ravia.Events | Error | Invalid or anonymous lambda event handler binding
RAV021 | Ravia.Assets | Error | Embedded image asset not found in RaviaAsset items
RAV024 | Ravia.Razor | Error | Invalid or ambiguous RenderFragment slot usage on custom component
RAV025 | Ravia.Tailwind | Error | Interactive Tailwind variant prefix not supported on custom component Class attribute
RAV026 | Ravia.Tailwind | Error | Custom component does not declare [Parameter] StyleOverride Style for Class attribute
RAV027 | Ravia.Razor | Error | Invalid @bind two-way binding declaration or target
RAV028 | Ravia.Events | Error | Unsupported captured-key event lambda shape
RAV029 | Ravia.Tailwind | Error | Tailwind motion directive not supported on custom component Class attribute
RAV030 | Ravia.Razor | Error | Invalid [RaviaPreview] target, signature, accessibility, or duplicate preview name
RAV031 | Ravia.DI | Error | Ambiguous constructor for compile-time component dependency injection
RAV032 | Ravia.DI | Error | Unsupported parameter modifier on compile-time DI component constructor
RAV033 | Ravia.DI | Error | Invalid, duplicate, or inaccessible @inject / [Inject] declaration
RAV034 | Ravia.Tailwind | Error | Invalid custom theme definition in ravia.theme.json or ravia.theme.css
RAV035 | Ravia.Assets | Error | Invalid, duplicate, or missing-Family RaviaFont declaration
RAV036 | Ravia.Razor | Error | Invalid RichText or Span placement, child element, or layout utility token
RAV037 | Ravia.Motion | Warning | transition-layout inside an unkeyed loop requires an explicit @key attribute
RAV040 | Ravia.Localization | Error | Malformed .arb/.ravia.l10n.json catalog, orphan @key metadata, or invalid locale/key
RAV041 | Ravia.Localization | Warning | Missing localization key in non-template locale (falls back to parent/template)
RAV042 | Ravia.Localization | Error | Localization placeholder name or type mismatch between template and translation
RAV043 | Ravia.Localization | Error | Invalid ICU MessageFormat syntax in localization catalog
RAV044 | Ravia.Localization | Error | Duplicate localization key, locale, catalog, or C# member collision
RAV045 | Ravia.Localization | Error | Unsupported localization placeholder type or format specifier
RAV046 | Ravia.Razor | Error | Invalid, duplicate, or unsupported @typeparam directive or constraint
RAV047 | Ravia.Razor | Error | Unable to infer or disambiguate generic type argument(s) for component
RAV048 | Ravia.Razor | Error | Invalid, duplicate, circular, or non-RaviaComponent @inherits base class
RAV049 | Ravia.Razor | Error | Invalid @ref attribute target or usage on a built-in primitive element
RAV061 | Ravia.Routing | Error | Invalid @page route template, parameter/option mismatch, duplicate route, cycle, or navigation literal
RAV069 | Ravia.Tailwind | Error | Invalid visual-FX Tailwind token argument, conflicting backdrop glass mode, or invalid <SystemMaterial> attribute
RAV070 | Ravia.NativeModule | Error | Invalid [RaviaNativeModule] class declaration (must be non-generic, non-static partial class)
RAV071 | Ravia.NativeModule | Error | [RaviaNativeModule] requires AllowUnsafeBlocks=true for zero-GC FFI and [UnmanagedCallersOnly]
RAV072 | Ravia.NativeModule | Error | Unsupported parameter, return, or event payload type in [RaviaNativeMethod] or [RaviaNativeEvent]
RAV073 | Ravia.NativeModule | Error | Duplicate Apple C entry point or Android JNI method signature within [RaviaNativeModule]
RAV074 | Ravia.NativeModule | Error | Invalid [RaviaNativeModule] name, library, JNI class, pool capacity, or event signature
RAV075 | Ravia.NativeModule | Error | [RaviaNativeMethod] or [RaviaNativeEvent] must be declared on a non-static partial method
RAV076 | Ravia.NativeModule | Warning | Synchronous [RaviaNativeMethod] declares a CancellationToken that cannot cancel in-flight native calls
RAV080 | Ravia.Assets | Error | Duplicate model asset package or logical name
RAV090 | Ravia.Styling | Error | Invalid .ravia.css stylesheet syntax or unsupported selector
RAV091 | Ravia.Styling | Error | Unknown style property or invalid value/unit in .ravia.css
RAV092 | Ravia.Styling | Error | Invalid non-color @theme token declaration, unit, kind, or alias cycle
RAV093 | Ravia.Styling | Error | Duplicate normalized design system name or utility/class collision
RAV094 | Ravia.Styling | Error | Unknown or ambiguous stylesheet component target or library alias
RAV095 | Ravia.Styling | Error | Unknown or unpublished component @part in stylesheet
RAV096 | Ravia.Styling | Error | Public class, variant, or scope missing from a switchable design system
RAV097 | Ravia.Styling | Error | Cyclic @apply helper class reference in .ravia.css
RAV098 | Ravia.Styling | Error | Invalid Unstyled, Variant, or StyleVariant combination on component markup
RAV099 | Ravia.Styling | Error | Style identity hash collision across targets, parts, scopes, variants, or classes
