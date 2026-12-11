using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.Emission;

internal enum EventHandlerParamKind : byte
{
    None = 0,
    InUiEvent = 1,
    ByValueUiEvent = 2,
    DropPayloadOnly = 3,
    DropPayloadAndInArgs = 4,
    DropPayloadAndByValueArgs = 5,
    CanvasContextOnly = 6,
    CanvasContextAndSize = 7,
}

internal readonly struct PartialMethodSignature : IEquatable<PartialMethodSignature>, IComparable<PartialMethodSignature>
{
    public readonly string Namespace;
    public readonly string ClassName;
    public readonly int Arity;
    public readonly string MethodName;
    public readonly EventHandlerParamKind ParamKind;

    public PartialMethodSignature(
        string @namespace,
        string className,
        string methodName,
        EventHandlerParamKind paramKind,
        int arity = 0)
    {
        Namespace = @namespace;
        ClassName = className;
        Arity = arity;
        MethodName = methodName;
        ParamKind = paramKind;
    }

    public bool Equals(PartialMethodSignature other) =>
        Arity == other.Arity &&
        ParamKind == other.ParamKind &&
        string.Equals(Namespace, other.Namespace, StringComparison.Ordinal) &&
        string.Equals(ClassName, other.ClassName, StringComparison.Ordinal) &&
        string.Equals(MethodName, other.MethodName, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is PartialMethodSignature other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(Namespace);
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(ClassName);
            h = (h * 397) ^ Arity;
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(MethodName);
            h = (h * 397) ^ (int)ParamKind;
            return h;
        }
    }

    public int CompareTo(PartialMethodSignature other)
    {
        int c = StringComparer.Ordinal.Compare(Namespace, other.Namespace);
        if (c != 0) return c;
        c = StringComparer.Ordinal.Compare(ClassName, other.ClassName);
        if (c != 0) return c;
        c = Arity.CompareTo(other.Arity);
        if (c != 0) return c;
        c = StringComparer.Ordinal.Compare(MethodName, other.MethodName);
        if (c != 0) return c;
        return ((byte)ParamKind).CompareTo((byte)other.ParamKind);
    }
}

internal static class EventHandlerSignatureTable
{
    public static PartialMethodSignature? TryExtract(MethodDeclarationSyntax method)
    {
        if (method.Parent is not ClassDeclarationSyntax cls || !cls.Modifiers.Any(SyntaxKind.PartialKeyword))
        {
            return null;
        }

        if (!TryClassifyParameters(method.ParameterList.Parameters, out EventHandlerParamKind kind))
        {
            return null;
        }

        string ns = ExtractEnclosingNamespace(cls);
        int arity = cls.TypeParameterList?.Parameters.Count ?? 0;
        return new PartialMethodSignature(ns, cls.Identifier.ValueText, method.Identifier.ValueText, kind, arity);
    }

    public static EquatableArray<PartialMethodSignature> Normalize(ImmutableArray<PartialMethodSignature> raw)
    {
        if (raw.IsDefaultOrEmpty)
        {
            return EquatableArray<PartialMethodSignature>.Empty;
        }

        var list = new List<PartialMethodSignature>(raw.Length);
        var seen = new HashSet<PartialMethodSignature>();
        for (int i = 0; i < raw.Length; i++)
        {
            if (seen.Add(raw[i]))
            {
                list.Add(raw[i]);
            }
        }

        list.Sort();
        return EquatableArray<PartialMethodSignature>.FromList(list);
    }

    public static List<PartialMethodSignature> ExtractFromCodeBlocks(
        EquatableArray<RazorCodeBlock> codeBlocks,
        string ns,
        string componentName,
        int arity = 0)
    {
        var results = new List<PartialMethodSignature>();
        if (codeBlocks.IsEmpty)
        {
            return results;
        }

        for (int i = 0; i < codeBlocks.Length; i++)
        {
            string code = codeBlocks[i].Code;
            if (string.IsNullOrWhiteSpace(code))
            {
                continue;
            }

            SyntaxTree tree = CSharpSyntaxTree.ParseText("partial class __RaviaCodeBlock {\n" + code + "\n}");
            if (tree.GetRoot() is not CompilationUnitSyntax cu)
            {
                continue;
            }

            foreach (MemberDeclarationSyntax member in cu.Members)
            {
                if (member is not ClassDeclarationSyntax cls)
                {
                    continue;
                }

                foreach (MemberDeclarationSyntax clsMember in cls.Members)
                {
                    if (clsMember is MethodDeclarationSyntax m &&
                        TryClassifyParameters(m.ParameterList.Parameters, out EventHandlerParamKind kind))
                    {
                        results.Add(new PartialMethodSignature(ns, componentName, m.Identifier.ValueText, kind, arity));
                    }
                }
            }
        }

        return results;
    }

    public static string ResolveCallArgs(
        string handlerName,
        bool explicitPassEvent,
        string ns,
        string componentName,
        EquatableArray<PartialMethodSignature> externalMethods,
        List<PartialMethodSignature> localMethods,
        int arity = 0)
    {
        if (explicitPassEvent)
        {
            return "(in e)";
        }

        string lookup = handlerName.StartsWith("this.", StringComparison.Ordinal)
            ? handlerName.Substring(5)
            : handlerName;
        if (lookup.IndexOf('.') >= 0)
        {
            return "()";
        }

        bool hasZeroParam = false;
        bool hasInUiEvent = false;
        bool hasByValueUiEvent = false;

        ScanList(localMethods, ns, componentName, arity, lookup, ref hasZeroParam, ref hasInUiEvent, ref hasByValueUiEvent);
        for (int i = 0; i < externalMethods.Length; i++)
        {
            PartialMethodSignature sig = externalMethods[i];
            if (sig.Arity == arity &&
                string.Equals(sig.Namespace, ns, StringComparison.Ordinal) &&
                string.Equals(sig.ClassName, componentName, StringComparison.Ordinal) &&
                string.Equals(sig.MethodName, lookup, StringComparison.Ordinal))
            {
                RecordKind(sig.ParamKind, ref hasZeroParam, ref hasInUiEvent, ref hasByValueUiEvent);
            }
        }

        if (hasZeroParam)
        {
            return "()";
        }

        if (hasInUiEvent)
        {
            return "(in e)";
        }

        if (hasByValueUiEvent)
        {
            return "(e)";
        }

        return "()";
    }

    public static string ResolveDropCallArgs(
        string handlerName,
        string payloadVar,
        string argsVar,
        string ns,
        string componentName,
        EquatableArray<PartialMethodSignature> externalMethods,
        List<PartialMethodSignature> localMethods,
        out bool usesArgs,
        int arity = 0)
    {
        usesArgs = false;
        string lookup = handlerName.StartsWith("this.", StringComparison.Ordinal)
            ? handlerName.Substring(5)
            : handlerName;
        if (lookup.IndexOf('.') >= 0)
        {
            return $"({payloadVar})";
        }

        bool hasZeroParam = false;
        bool hasInUiEvent = false;
        bool hasByValueUiEvent = false;
        bool hasPayloadOnly = false;
        bool hasPayloadAndInArgs = false;
        bool hasPayloadAndByValArgs = false;

        ScanDropList(localMethods, ns, componentName, arity, lookup,
            ref hasZeroParam, ref hasInUiEvent, ref hasByValueUiEvent,
            ref hasPayloadOnly, ref hasPayloadAndInArgs, ref hasPayloadAndByValArgs);
        for (int i = 0; i < externalMethods.Length; i++)
        {
            PartialMethodSignature sig = externalMethods[i];
            if (sig.Arity == arity &&
                string.Equals(sig.Namespace, ns, StringComparison.Ordinal) &&
                string.Equals(sig.ClassName, componentName, StringComparison.Ordinal) &&
                string.Equals(sig.MethodName, lookup, StringComparison.Ordinal))
            {
                RecordDropKind(sig.ParamKind,
                    ref hasZeroParam, ref hasInUiEvent, ref hasByValueUiEvent,
                    ref hasPayloadOnly, ref hasPayloadAndInArgs, ref hasPayloadAndByValArgs);
            }
        }

        if (hasPayloadAndInArgs)
        {
            usesArgs = true;
            return $"({payloadVar}, in {argsVar})";
        }

        if (hasPayloadAndByValArgs)
        {
            usesArgs = true;
            return $"({payloadVar}, {argsVar})";
        }

        if (hasPayloadOnly)
        {
            return $"({payloadVar})";
        }

        if (hasZeroParam)
        {
            return "()";
        }

        if (hasInUiEvent)
        {
            return "(in e)";
        }

        if (hasByValueUiEvent)
        {
            return "(e)";
        }

        return $"({payloadVar})";
    }

    public static string ResolveCanvasPaintCallArgs(
        string ns,
        string componentName,
        string methodName,
        List<PartialMethodSignature> codeBlockSignatures,
        EquatableArray<PartialMethodSignature> partialSignatures,
        string ctxVar,
        string widthVar,
        string heightVar,
        int arity = 0)
    {
        bool hasContextOnly = false;
        bool hasContextAndSize = false;
        ScanCanvasPaintList(codeBlockSignatures, ns, componentName, arity, methodName, ref hasContextOnly, ref hasContextAndSize);
        if (!partialSignatures.IsEmpty)
        {
            for (int i = 0; i < partialSignatures.Length; i++)
            {
                PartialMethodSignature sig = partialSignatures[i];
                if (sig.Arity == arity &&
                    string.Equals(sig.Namespace, ns, StringComparison.Ordinal) &&
                    string.Equals(sig.ClassName, componentName, StringComparison.Ordinal) &&
                    string.Equals(sig.MethodName, methodName, StringComparison.Ordinal))
                {
                    if (sig.ParamKind == EventHandlerParamKind.CanvasContextOnly) hasContextOnly = true;
                    else if (sig.ParamKind == EventHandlerParamKind.CanvasContextAndSize) hasContextAndSize = true;
                }
            }
        }

        if (hasContextOnly && !hasContextAndSize)
        {
            return $"(ref {ctxVar})";
        }

        return $"(ref {ctxVar}, {widthVar}, {heightVar})";
    }

    private static void ScanCanvasPaintList(
        List<PartialMethodSignature> list,
        string ns,
        string componentName,
        int arity,
        string methodName,
        ref bool hasContextOnly,
        ref bool hasContextAndSize)
    {
        for (int i = 0; i < list.Count; i++)
        {
            PartialMethodSignature sig = list[i];
            if (sig.Arity == arity &&
                string.Equals(sig.Namespace, ns, StringComparison.Ordinal) &&
                string.Equals(sig.ClassName, componentName, StringComparison.Ordinal) &&
                string.Equals(sig.MethodName, methodName, StringComparison.Ordinal))
            {
                if (sig.ParamKind == EventHandlerParamKind.CanvasContextOnly) hasContextOnly = true;
                else if (sig.ParamKind == EventHandlerParamKind.CanvasContextAndSize) hasContextAndSize = true;
            }
        }
    }

    private static void ScanDropList(
        List<PartialMethodSignature> list,
        string ns,
        string componentName,
        int arity,
        string methodName,
        ref bool hasZeroParam,
        ref bool hasInUiEvent,
        ref bool hasByValueUiEvent,
        ref bool hasPayloadOnly,
        ref bool hasPayloadAndInArgs,
        ref bool hasPayloadAndByValArgs)
    {
        for (int i = 0; i < list.Count; i++)
        {
            PartialMethodSignature sig = list[i];
            if (sig.Arity == arity &&
                string.Equals(sig.Namespace, ns, StringComparison.Ordinal) &&
                string.Equals(sig.ClassName, componentName, StringComparison.Ordinal) &&
                string.Equals(sig.MethodName, methodName, StringComparison.Ordinal))
            {
                RecordDropKind(sig.ParamKind,
                    ref hasZeroParam, ref hasInUiEvent, ref hasByValueUiEvent,
                    ref hasPayloadOnly, ref hasPayloadAndInArgs, ref hasPayloadAndByValArgs);
            }
        }
    }

    private static void RecordDropKind(
        EventHandlerParamKind kind,
        ref bool hasZeroParam,
        ref bool hasInUiEvent,
        ref bool hasByValueUiEvent,
        ref bool hasPayloadOnly,
        ref bool hasPayloadAndInArgs,
        ref bool hasPayloadAndByValArgs)
    {
        switch (kind)
        {
            case EventHandlerParamKind.None: hasZeroParam = true; break;
            case EventHandlerParamKind.InUiEvent: hasInUiEvent = true; break;
            case EventHandlerParamKind.ByValueUiEvent: hasByValueUiEvent = true; break;
            case EventHandlerParamKind.DropPayloadOnly: hasPayloadOnly = true; break;
            case EventHandlerParamKind.DropPayloadAndInArgs: hasPayloadAndInArgs = true; break;
            case EventHandlerParamKind.DropPayloadAndByValueArgs: hasPayloadAndByValArgs = true; break;
        }
    }

    private static void ScanList(
        List<PartialMethodSignature> list,
        string ns,
        string componentName,
        int arity,
        string methodName,
        ref bool hasZeroParam,
        ref bool hasInUiEvent,
        ref bool hasByValueUiEvent)
    {
        for (int i = 0; i < list.Count; i++)
        {
            PartialMethodSignature sig = list[i];
            if (sig.Arity == arity &&
                string.Equals(sig.Namespace, ns, StringComparison.Ordinal) &&
                string.Equals(sig.ClassName, componentName, StringComparison.Ordinal) &&
                string.Equals(sig.MethodName, methodName, StringComparison.Ordinal))
            {
                RecordKind(sig.ParamKind, ref hasZeroParam, ref hasInUiEvent, ref hasByValueUiEvent);
            }
        }
    }

    private static void RecordKind(
        EventHandlerParamKind kind,
        ref bool hasZeroParam,
        ref bool hasInUiEvent,
        ref bool hasByValueUiEvent)
    {
        switch (kind)
        {
            case EventHandlerParamKind.None:
                hasZeroParam = true;
                break;
            case EventHandlerParamKind.InUiEvent:
                hasInUiEvent = true;
                break;
            case EventHandlerParamKind.ByValueUiEvent:
                hasByValueUiEvent = true;
                break;
        }
    }

    private static bool TryClassifyParameters(
        SeparatedSyntaxList<ParameterSyntax> parameters,
        out EventHandlerParamKind kind)
    {
        if (parameters.Count == 0)
        {
            kind = EventHandlerParamKind.None;
            return true;
        }

        if (parameters.Count == 1)
        {
            ParameterSyntax p = parameters[0];
            if (p.Type is not null && IsCanvasDrawContextTypeSyntax(p.Type) && p.Modifiers.Any(SyntaxKind.RefKeyword))
            {
                kind = EventHandlerParamKind.CanvasContextOnly;
                return true;
            }

            if (p.Type is not null && IsUiEventTypeSyntax(p.Type))
            {
                bool isIn = p.Modifiers.Any(SyntaxKind.InKeyword) ||
                    (p.Modifiers.Any(SyntaxKind.RefKeyword) && p.Modifiers.Any(SyntaxKind.ReadOnlyKeyword));
                if (isIn)
                {
                    kind = EventHandlerParamKind.InUiEvent;
                    return true;
                }

                if (!p.Modifiers.Any(SyntaxKind.RefKeyword) && !p.Modifiers.Any(SyntaxKind.OutKeyword))
                {
                    kind = EventHandlerParamKind.ByValueUiEvent;
                    return true;
                }
            }
            else if (p.Type is not null && !p.Modifiers.Any(SyntaxKind.RefKeyword) && !p.Modifiers.Any(SyntaxKind.OutKeyword))
            {
                kind = EventHandlerParamKind.DropPayloadOnly;
                return true;
            }
        }

        if (parameters.Count == 2)
        {
            ParameterSyntax p0 = parameters[0];
            ParameterSyntax p1 = parameters[1];
            if (p0.Type is not null &&
                !p0.Modifiers.Any(SyntaxKind.RefKeyword) &&
                !p0.Modifiers.Any(SyntaxKind.OutKeyword) &&
                p1.Type is not null &&
                IsDropEventArgsTypeSyntax(p1.Type))
            {
                bool isIn = p1.Modifiers.Any(SyntaxKind.InKeyword) ||
                    (p1.Modifiers.Any(SyntaxKind.RefKeyword) && p1.Modifiers.Any(SyntaxKind.ReadOnlyKeyword));
                if (isIn)
                {
                    kind = EventHandlerParamKind.DropPayloadAndInArgs;
                    return true;
                }

                if (!p1.Modifiers.Any(SyntaxKind.RefKeyword) && !p1.Modifiers.Any(SyntaxKind.OutKeyword))
                {
                    kind = EventHandlerParamKind.DropPayloadAndByValueArgs;
                    return true;
                }
            }
        }

        if (parameters.Count == 3)
        {
            ParameterSyntax p0 = parameters[0];
            ParameterSyntax p1 = parameters[1];
            ParameterSyntax p2 = parameters[2];
            if (p0.Type is not null &&
                IsCanvasDrawContextTypeSyntax(p0.Type) &&
                p0.Modifiers.Any(SyntaxKind.RefKeyword) &&
                p1.Type is not null &&
                IsFloatTypeSyntax(p1.Type) &&
                p2.Type is not null &&
                IsFloatTypeSyntax(p2.Type))
            {
                kind = EventHandlerParamKind.CanvasContextAndSize;
                return true;
            }
        }

        kind = EventHandlerParamKind.None;
        return false;
    }

    private static bool IsCanvasDrawContextTypeSyntax(TypeSyntax type) => type switch
    {
        IdentifierNameSyntax id => string.Equals(id.Identifier.ValueText, "CanvasDrawContext", StringComparison.Ordinal),
        QualifiedNameSyntax q => string.Equals(q.Right.Identifier.ValueText, "CanvasDrawContext", StringComparison.Ordinal),
        AliasQualifiedNameSyntax a => string.Equals(a.Name.Identifier.ValueText, "CanvasDrawContext", StringComparison.Ordinal),
        _ => false,
    };

    private static bool IsFloatTypeSyntax(TypeSyntax type) => type switch
    {
        PredefinedTypeSyntax p => p.Keyword.IsKind(SyntaxKind.FloatKeyword),
        IdentifierNameSyntax id => string.Equals(id.Identifier.ValueText, "Single", StringComparison.Ordinal),
        QualifiedNameSyntax q => string.Equals(q.Right.Identifier.ValueText, "Single", StringComparison.Ordinal),
        AliasQualifiedNameSyntax a => string.Equals(a.Name.Identifier.ValueText, "Single", StringComparison.Ordinal),
        _ => false,
    };

    private static bool IsDropEventArgsTypeSyntax(TypeSyntax type) => type switch
    {
        IdentifierNameSyntax id => string.Equals(id.Identifier.ValueText, "DropEventArgs", StringComparison.Ordinal),
        QualifiedNameSyntax q => string.Equals(q.Right.Identifier.ValueText, "DropEventArgs", StringComparison.Ordinal),
        AliasQualifiedNameSyntax a => string.Equals(a.Name.Identifier.ValueText, "DropEventArgs", StringComparison.Ordinal),
        _ => false,
    };

    private static bool IsUiEventTypeSyntax(TypeSyntax type) => type switch
    {
        IdentifierNameSyntax id => string.Equals(id.Identifier.ValueText, "UiEvent", StringComparison.Ordinal),
        QualifiedNameSyntax q => string.Equals(q.Right.Identifier.ValueText, "UiEvent", StringComparison.Ordinal),
        AliasQualifiedNameSyntax a => string.Equals(a.Name.Identifier.ValueText, "UiEvent", StringComparison.Ordinal),
        _ => false,
    };

    private static string ExtractEnclosingNamespace(SyntaxNode node)
    {
        var parts = new List<string>(2);
        for (SyntaxNode? cur = node.Parent; cur is not null; cur = cur.Parent)
        {
            if (cur is BaseNamespaceDeclarationSyntax ns)
            {
                parts.Add(ns.Name.ToString());
            }
        }

        if (parts.Count == 0)
        {
            return string.Empty;
        }

        parts.Reverse();
        return string.Join(".", parts);
    }
}
