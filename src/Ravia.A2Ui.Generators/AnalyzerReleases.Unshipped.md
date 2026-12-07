; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
A2UI001 | Ravia.A2Ui | Error | [A2UiCatalogComponent] target must be a non-abstract accessible RaviaComponent in C# source with a public parameterless constructor
A2UI002 | Ravia.A2Ui | Error | [A2UiCatalogComponent] or [A2UiCatalog] requires non-empty catalogId and componentType identifiers
A2UI003 | Ravia.A2Ui | Error | [A2UiProp] property type is not supported by NativeAOT A2UI binder generation
A2UI004 | Ravia.A2Ui | Error | [A2UiProp(TwoWay = true)] requires a matching public [Parameter] RaviaCallback<T> named <Property>Changed
A2UI005 | Ravia.A2Ui | Error | Duplicate (catalogId, componentType) registration in the same compilation
A2UI006 | Ravia.A2Ui | Error | Duplicate JSON property name declared on the same [A2UiCatalogComponent]
