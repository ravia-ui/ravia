using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Ravia.Analyzers;

/// <summary>
/// Flags any <c>out</c> discard (<c>out _</c>, <c>out var _</c>, or <c>out T? _</c>) passed to an
/// <c>out</c> parameter instantiated with a non-nullable reference type that carries
/// <c>[MaybeNullWhen]</c>, <c>[MaybeNull]</c>, or <c>[CanBeNull]</c>. JetBrains ReSharper emits
/// <c>CS8601</c> ("Possible null reference assignment") on all <c>out</c> discards in this position
/// regardless of explicit <c>T?</c> syntax; failing the build via <c>TreatWarningsAsErrors=true</c>
/// keeps CLI builds and Rider 100% aligned.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NullableOutDiscardAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Diagnostic ID for <c>out</c> discards on <c>[MaybeNullWhen]</c> non-nullable reference parameters.</summary>
    public const string DiagnosticId = "RVIA1001";

    /// <summary>Diagnostic descriptor for <see cref="DiagnosticId"/>.</summary>
    public static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "Do not pass an 'out' discard to a [MaybeNullWhen] non-nullable reference parameter",
        messageFormat: "Do not use an 'out' discard ('_') for [MaybeNullWhen] / [MaybeNull] non-nullable reference out parameter '{1}' (triggers Rider/ReSharper CS8601); use a key-only Remove overload or a named 'out {0}? value' local instead",
        category: "Ravia.Nullability",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Passing any 'out' discard ('out _', 'out var _', or 'out T? _') to a [MaybeNullWhen] or [MaybeNull] non-nullable reference out parameter triggers Rider/ReSharper CS8601; use IDictionary<K,V>.Remove(key) or a named 'out T? local' variable instead.");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        if (context is null)
        {
            return;
        }

        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(AnalyzeArgument, OperationKind.Argument);
    }

    private static void AnalyzeArgument(OperationAnalysisContext context)
    {
        var arg = (IArgumentOperation)context.Operation;
        IParameterSymbol? param = arg.Parameter;
        if (param is null || param.RefKind != RefKind.Out || arg.Value is not IDiscardOperation)
        {
            return;
        }

        if (arg.SemanticModel is { } model &&
            !model.GetNullableContext(arg.Syntax.SpanStart).AnnotationsEnabled())
        {
            return;
        }

        if (!param.Type.IsReferenceType ||
            param.NullableAnnotation == NullableAnnotation.Annotated ||
            !HasMaybeNullContract(param))
        {
            return;
        }

        string minimalType = param.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        Location location = arg.Syntax is ArgumentSyntax argSyntax
            ? argSyntax.Expression.GetLocation()
            : arg.Syntax.GetLocation();
        context.ReportDiagnostic(Diagnostic.Create(Rule, location, minimalType, param.Name));
    }

    private static bool HasMaybeNullContract(IParameterSymbol parameter) =>
        ContainsMaybeNullAttribute(parameter.GetAttributes()) ||
        (!SymbolEqualityComparer.Default.Equals(parameter, parameter.OriginalDefinition) &&
         ContainsMaybeNullAttribute(parameter.OriginalDefinition.GetAttributes()));

    private static bool ContainsMaybeNullAttribute(ImmutableArray<AttributeData> attributes)
    {
        for (int i = 0; i < attributes.Length; i++)
        {
            string? name = attributes[i].AttributeClass?.Name;
            if (name is "MaybeNullWhenAttribute" or "MaybeNullAttribute" or "CanBeNullAttribute")
            {
                return true;
            }
        }

        return false;
    }
}
