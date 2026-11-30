using System.Globalization;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private static string? BuildDefaultFocusRingArg(int styleId, ParsedClassAttribute parsedClass)
    {
        if (!parsedClass.IsConditional)
        {
            return parsedClass.Primary.HasFocus ? "false" : null;
        }

        bool trueHasFocus = parsedClass.Primary.HasFocus;
        bool falseHasFocus = parsedClass.FalseBranch is not null && parsedClass.FalseBranch.HasFocus;
        if (trueHasFocus && falseHasFocus)
        {
            return "false";
        }

        if (!trueHasFocus && !falseHasFocus)
        {
            return null;
        }

        string condVar = "__c" + styleId.ToString(CultureInfo.InvariantCulture);
        return trueHasFocus ? "!" + condVar : condVar;
    }

    private string EmitStyleResolution(
        int styleId,
        string prefix,
        ParsedClassAttribute parsedClass,
        bool isButton,
        bool isContainer,
        bool isText,
        bool forceLocalStyleVar,
        string keyArg,
        int indent)
    {
        string styleVar = "__s" + styleId.ToString(CultureInfo.InvariantCulture);

        if (!parsedClass.IsConditional)
        {
            StyleCodeEmitter.EmitBaseStyleMethod(_styleMethods, prefix, parsedClass.Primary.Base, isButton);
            string baseCallArgs = parsedClass.Primary.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
            if (!parsedClass.Primary.HasAnyVariant && !forceLocalStyleVar)
            {
                return prefix + "(" + baseCallArgs + ")";
            }

            AppendIndent(indent);
            _renderBody.Append("global::Ravia.Style ").Append(styleVar).Append(" = ")
                .Append(prefix).Append('(').Append(baseCallArgs).AppendLine(");");
            if (isContainer || isText)
            {
                EmitInheritedDynamicTextFallbacks(parsedClass, condVar: null, styleVar, indent, applyToAllUnsetBase: isText);
            }

            if (parsedClass.Primary.HasHover)
            {
                StyleCodeEmitter.EmitVariantStyleMethod(_styleMethods, prefix + "_Hover", parsedClass.Primary.Hover);
                AppendIndent(indent);
                _renderBody.Append("if (b.IsHovered(selfId.Value, ").Append(keyArg).Append(")) { ")
                    .Append(styleVar).Append(" = ").Append(prefix).Append("_Hover(in ").Append(styleVar).AppendLine("); }");
            }

            if (parsedClass.Primary.HasFocus)
            {
                StyleCodeEmitter.EmitVariantStyleMethod(_styleMethods, prefix + "_Focus", parsedClass.Primary.Focus);
                AppendIndent(indent);
                _renderBody.Append("if (b.IsFocused(selfId.Value, ").Append(keyArg).Append(")) { ")
                    .Append(styleVar).Append(" = ").Append(prefix).Append("_Focus(in ").Append(styleVar).AppendLine("); }");
            }

            if (parsedClass.Primary.HasActive)
            {
                StyleCodeEmitter.EmitVariantStyleMethod(_styleMethods, prefix + "_Active", parsedClass.Primary.Active);
                AppendIndent(indent);
                _renderBody.Append("if (b.IsPressed(selfId.Value, ").Append(keyArg).Append(")) { ")
                    .Append(styleVar).Append(" = ").Append(prefix).Append("_Active(in ").Append(styleVar).AppendLine("); }");
            }

            return "in " + styleVar;
        }

        // Conditional Class
        CompiledStyleSpec trueSpec = parsedClass.Primary;
        CompiledStyleSpec falseSpec = parsedClass.FalseBranch!;

        string condVar = "__c" + styleId.ToString(CultureInfo.InvariantCulture);
        string trueMethod = prefix + "_T";
        string falseMethod = prefix + "_F";

        StyleCodeEmitter.EmitBaseStyleMethod(_styleMethods, trueMethod, trueSpec.Base, isButton);
        StyleCodeEmitter.EmitBaseStyleMethod(_styleMethods, falseMethod, falseSpec.Base, isButton);
        string trueArgs = trueSpec.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;
        string falseArgs = falseSpec.Base.HasAnySafePadding ? "in b.SafeAreaInsets" : string.Empty;

        AppendIndent(indent);
        _renderBody.Append("bool ").Append(condVar).Append(" = (").Append(parsedClass.ConditionExpression).AppendLine(");");
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.Style ").Append(styleVar).Append(" = ")
            .Append(condVar).Append(" ? ").Append(trueMethod).Append('(').Append(trueArgs).Append(") : ")
            .Append(falseMethod).Append('(').Append(falseArgs).AppendLine(");");
        if (isContainer || isText)
        {
            EmitInheritedDynamicTextFallbacks(parsedClass, condVar, styleVar, indent, applyToAllUnsetBase: isText);
        }

        EmitConditionalVariant("Hover", "IsHovered", trueSpec.HasHover, falseSpec.HasHover, trueSpec.Hover, falseSpec.Hover, trueMethod, falseMethod, condVar, styleVar, keyArg, indent);
        EmitConditionalVariant("Focus", "IsFocused", trueSpec.HasFocus, falseSpec.HasFocus, trueSpec.Focus, falseSpec.Focus, trueMethod, falseMethod, condVar, styleVar, keyArg, indent);
        EmitConditionalVariant("Active", "IsPressed", trueSpec.HasActive, falseSpec.HasActive, trueSpec.Active, falseSpec.Active, trueMethod, falseMethod, condVar, styleVar, keyArg, indent);

        return "in " + styleVar;
    }

    private void EmitConditionalVariant(
        string suffix,
        string checkMethod,
        bool hasTrue,
        bool hasFalse,
        StyleDelta trueDelta,
        StyleDelta falseDelta,
        string trueMethod,
        string falseMethod,
        string condVar,
        string styleVar,
        string keyArg,
        int indent)
    {
        if (!hasTrue && !hasFalse)
        {
            return;
        }

        if (hasTrue)
        {
            StyleCodeEmitter.EmitVariantStyleMethod(_styleMethods, trueMethod + "_" + suffix, trueDelta);
        }

        if (hasFalse)
        {
            StyleCodeEmitter.EmitVariantStyleMethod(_styleMethods, falseMethod + "_" + suffix, falseDelta);
        }

        AppendIndent(indent);
        if (hasTrue && hasFalse)
        {
            _renderBody.Append("if (b.").Append(checkMethod).Append("(selfId.Value, ").Append(keyArg).Append(")) { ")
                .Append(styleVar).Append(" = ").Append(condVar).Append(" ? ")
                .Append(trueMethod).Append('_').Append(suffix).Append("(in ").Append(styleVar).Append(") : ")
                .Append(falseMethod).Append('_').Append(suffix).Append("(in ").Append(styleVar).AppendLine("); }");
        }
        else if (hasTrue)
        {
            _renderBody.Append("if (b.").Append(checkMethod).Append("(selfId.Value, ").Append(keyArg).Append(") && ").Append(condVar).Append(") { ")
                .Append(styleVar).Append(" = ").Append(trueMethod).Append('_').Append(suffix).Append("(in ").Append(styleVar).AppendLine("); }");
        }
        else
        {
            _renderBody.Append("if (b.").Append(checkMethod).Append("(selfId.Value, ").Append(keyArg).Append(") && !").Append(condVar).Append(") { ")
                .Append(styleVar).Append(" = ").Append(falseMethod).Append('_').Append(suffix).Append("(in ").Append(styleVar).AppendLine("); }");
        }
    }
}
