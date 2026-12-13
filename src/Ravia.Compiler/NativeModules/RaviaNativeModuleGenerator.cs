using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Diagnostics;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.NativeModules;

/// <summary>
/// Standalone Roslyn <see cref="IIncrementalGenerator"/> compiling <c>[RaviaNativeModule]</c> partial
/// classes into zero-GC, NativeAOT-compatible Apple Swift/C-ABI and Android JNI C# interop bindings.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class RaviaNativeModuleGenerator : IIncrementalGenerator
{
    /// <summary>Tracking step name for semantic module discovery.</summary>
    internal const string DiscoverStepName = "RaviaNativeModule_Discover";

    /// <summary>Tracking step name for span-free emission models.</summary>
    internal const string EmissionModelStepName = "RaviaNativeModule_EmissionModel";

    /// <summary>Tracking step name for anchored diagnostics.</summary>
    internal const string DiagnosticsStepName = "RaviaNativeModule_Diagnostics";

    /// <summary>Tracking step name for shared assembly runtime support.</summary>
    internal const string RuntimeSupportStepName = "RaviaNativeModule_RuntimeSupport";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(static postInitCtx =>
        {
            postInitCtx.AddEmbeddedAttributeDefinition();
            postInitCtx.AddSource(NativeModuleAttributesSource.HintName, NativeModuleAttributesSource.Text);
        });

        IncrementalValueProvider<string?> targetOverrideProvider = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) =>
            {
                provider.GlobalOptions.TryGetValue("build_property.RaviaNativeModuleTarget", out string? raw);
                return string.IsNullOrWhiteSpace(raw) ? null : raw!.Trim();
            });

        IncrementalValuesProvider<NativeModuleDiscoveryOutcome> outcomes = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                fullyQualifiedMetadataName: NativeModuleAttributesSource.ModuleAttributeMetadataName,
                predicate: static (node, _) => node is TypeDeclarationSyntax,
                transform: static (ctx, ct) => NativeModuleDiscovery.ExtractFromAttributeContext(ctx, ct))
            .Where(static outcome => outcome is not null)
            .Select(static (outcome, _) => outcome!)
            .WithTrackingName(DiscoverStepName);

        // Separate diagnostics (with spans) from span-free emission models so unrelated edits stay Cached.
        IncrementalValuesProvider<EquatableArray<NativeModuleDiagnostic>> diagnosticsProvider = outcomes
            .Select(static (outcome, _) => outcome.Diagnostics)
            .Where(static diags => !diags.IsEmpty)
            .WithTrackingName(DiagnosticsStepName);

        context.RegisterSourceOutput(diagnosticsProvider, static (spc, diags) =>
        {
            for (int i = 0; i < diags.Length; i++)
            {
                NativeModuleDiagnostic d = diags[i];
                DiagnosticDescriptor descriptor = RaviaDiagnostics.Resolve(d.Id);
                object[] args = d.Arg2 is not null
                    ? new object[] { d.Arg0, d.Arg1 ?? string.Empty, d.Arg2 }
                    : d.Arg1 is not null
                        ? new object[] { d.Arg0, d.Arg1 }
                        : new object[] { d.Arg0 };
                spc.ReportDiagnostic(Diagnostic.Create(descriptor, d.ToLocation(), args));
            }
        });

        IncrementalValuesProvider<NativeModuleModel> validModules = outcomes
            .Select(static (outcome, _) => outcome.Model)
            .Where(static model => model is not null && model.IsClassValid)
            .Select(static (model, _) => model!)
            .WithTrackingName(EmissionModelStepName);

        // Emit one generated .NativeModule.g.cs per valid [RaviaNativeModule] partial class.
        context.RegisterSourceOutput(
            validModules.Combine(targetOverrideProvider),
            static (spc, pair) =>
            {
                NativeModuleModel model = pair.Left;
                NativeModuleTargetKind effectiveTarget = model.ResolveEffectiveCSharpTarget(pair.Right);
                string source = effectiveTarget == NativeModuleTargetKind.Android
                    ? AndroidCSharpEmitter.Emit(model)
                    : AppleCSharpEmitter.Emit(model);
                string hintName = SanitizeHintName(model.FullMetadataName) + ".NativeModule.g.cs";
                spc.AddSource(hintName, source);
            });

        // Emit shared per-assembly runtime support (resolver + async pools + event table) only when needed.
        IncrementalValueProvider<RuntimeSupportSpec> runtimeSupportSpec = validModules
            .Collect()
            .Combine(targetOverrideProvider)
            .Select(static (pair, _) => BuildRuntimeSupportSpec(pair.Left, pair.Right))
            .WithTrackingName(RuntimeSupportStepName);

        context.RegisterSourceOutput(runtimeSupportSpec, static (spc, spec) =>
        {
            string? source = NativeModuleRuntimeSupportSource.Build(
                spec.AppleLibraries.AsImmutableArray(),
                spec.NeedsResolver,
                spec.NeedsAsyncPools,
                spec.NeedsEventTables);
            if (source is not null)
            {
                spc.AddSource(NativeModuleRuntimeSupportSource.HintName, source);
            }
        });
    }

    private static RuntimeSupportSpec BuildRuntimeSupportSpec(
        ImmutableArray<NativeModuleModel> modules,
        string? msbuildTargetOverride)
    {
        if (modules.IsDefaultOrEmpty)
        {
            return RuntimeSupportSpec.Empty;
        }

        var appleLibs = new SortedSet<string>(StringComparer.Ordinal);
        bool needsResolver = false;
        bool needsAsync = false;
        bool needsEvents = false;

        for (int i = 0; i < modules.Length; i++)
        {
            NativeModuleModel m = modules[i];
            if (!m.IsClassValid || !m.AllowUnsafe)
            {
                continue;
            }

            if (m.ResolveEffectiveCSharpTarget(msbuildTargetOverride) == NativeModuleTargetKind.Apple)
            {
                needsResolver = true;
                appleLibs.Add(m.AppleLibrary);
            }

            if (m.HasAsyncMethods)
            {
                needsAsync = true;
            }

            if (m.HasEvents)
            {
                needsEvents = true;
            }
        }

        if (!needsResolver && !needsAsync && !needsEvents)
        {
            return RuntimeSupportSpec.Empty;
        }

        var libList = new List<string>(appleLibs.Count);
        foreach (string lib in appleLibs)
        {
            libList.Add(lib);
        }

        return new RuntimeSupportSpec(
            EquatableArray<string>.FromList(libList),
            needsResolver,
            needsAsync,
            needsEvents);
    }

    private static string SanitizeHintName(string fullName)
    {
        var sb = new StringBuilder(fullName.Length);
        for (int i = 0; i < fullName.Length; i++)
        {
            char c = fullName[i];
            sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '.' ? c : '_');
        }

        return sb.ToString();
    }

    private sealed record RuntimeSupportSpec(
        EquatableArray<string> AppleLibraries,
        bool NeedsResolver,
        bool NeedsAsyncPools,
        bool NeedsEventTables)
    {
        public static readonly RuntimeSupportSpec Empty = new(EquatableArray<string>.Empty, false, false, false);
    }
}
