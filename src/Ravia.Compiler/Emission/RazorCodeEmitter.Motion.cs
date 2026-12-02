using System.Globalization;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal sealed partial class RazorCodeEmitter
{
    private void EmitBaseVisualEffectResolution(
        string prefix,
        ParsedClassAttribute parsedClass,
        string?[] condVars,
        string fxVar,
        string hasFxVar,
        int indent)
    {
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            string segPrefix = prefix + "_Fx" + (parsedClass.IsMultiSegment ? "_S" + i.ToString(CultureInfo.InvariantCulture) : string.Empty);
            if (!seg.IsConditional)
            {
                EmitVisualEffectDeltaApplication(segPrefix, seg.Primary.Base, fxVar, hasFxVar, guardExpr: null, indent);
            }
            else
            {
                EmitConditionalVisualEffectDelta(segPrefix, seg.Primary.Base, seg.FalseBranch!.Base, condVars[i]!, fxVar, hasFxVar, indent);
            }
        }
    }

    private void EmitVisualEffectDeltaApplication(
        string methodName,
        StyleDelta? delta,
        string fxVar,
        string hasFxVar,
        string? guardExpr,
        int indent)
    {
        if (delta is not { HasAnyVisualEffect: true })
        {
            return;
        }

        StyleCodeEmitter.EmitVisualEffectDeltaMethod(_styleMethods, methodName, delta);
        AppendIndent(indent);
        if (guardExpr is not null)
        {
            _renderBody.Append("if (").Append(guardExpr).Append(") { ");
        }

        _renderBody.Append(fxVar).Append(" = ").Append(methodName).Append("(in ").Append(fxVar).Append("); ")
            .Append(hasFxVar).Append(" = true;");
        if (guardExpr is not null)
        {
            _renderBody.Append(" }");
        }

        _renderBody.AppendLine();
    }

    private void EmitConditionalVisualEffectDelta(
        string methodPrefix,
        StyleDelta? trueDelta,
        StyleDelta? falseDelta,
        string condVar,
        string fxVar,
        string hasFxVar,
        int indent,
        string methodSuffix = "")
    {
        bool hasTrue = trueDelta is { HasAnyVisualEffect: true };
        bool hasFalse = falseDelta is { HasAnyVisualEffect: true };
        if (!hasTrue && !hasFalse)
        {
            return;
        }

        string tName = methodPrefix + "_T" + methodSuffix;
        string fName = methodPrefix + "_F" + methodSuffix;
        if (hasTrue && hasFalse)
        {
            StyleCodeEmitter.EmitVisualEffectDeltaMethod(_styleMethods, tName, trueDelta!);
            StyleCodeEmitter.EmitVisualEffectDeltaMethod(_styleMethods, fName, falseDelta!);
            AppendIndent(indent);
            _renderBody.Append(fxVar).Append(" = ").Append(condVar).Append(" ? ")
                .Append(tName).Append("(in ").Append(fxVar).Append(") : ")
                .Append(fName).Append("(in ").Append(fxVar).Append("); ")
                .Append(hasFxVar).AppendLine(" = true;");
        }
        else if (hasTrue)
        {
            EmitVisualEffectDeltaApplication(tName, trueDelta, fxVar, hasFxVar, condVar, indent);
        }
        else
        {
            EmitVisualEffectDeltaApplication(fName, falseDelta, fxVar, hasFxVar, "!" + condVar, indent);
        }
    }

    private void EmitMotionDirectives(
        int styleId,
        ParsedClassAttribute parsedClass,
        string?[] condVars,
        string styleVar,
        string fxVar,
        string hasFxVar,
        string keyArg,
        int indent)
    {
        if (!parsedClass.HasAnyMotionDirective)
        {
            return;
        }

        EmitTransitionApplication(styleId, parsedClass, condVars, styleVar, fxVar, hasFxVar, keyArg, indent);
        EmitPresetAnimationApplication(styleId, parsedClass, condVars, styleVar, fxVar, hasFxVar, keyArg, indent);
    }

    private void EmitTransitionApplication(
        int styleId,
        ParsedClassAttribute parsedClass,
        string?[] condVars,
        string styleVar,
        string fxVar,
        string hasFxVar,
        string keyArg,
        int indent)
    {
        bool anyTransitionProp = false;
        bool anyConditionalTransition = false;
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            bool pHas = HasTransitionDirective(seg.Primary.Base);
            bool fHas = seg.FalseBranch is not null && HasTransitionDirective(seg.FalseBranch.Base);
            if (pHas || fHas)
            {
                if (seg.Primary.Base.TransitionPropertyMask.HasValue ||
                    (seg.FalseBranch?.Base.TransitionPropertyMask.HasValue ?? false))
                {
                    anyTransitionProp = true;
                }

                if (seg.IsConditional)
                {
                    anyConditionalTransition = true;
                }
            }
        }

        if (!anyTransitionProp)
        {
            return;
        }

        string tsVar = "__ts" + styleId.ToString(CultureInfo.InvariantCulture);
        if (!anyConditionalTransition)
        {
            ushort propsMask = 0;
            float duration = 0.15f;
            string easing = "EaseInOut";
            bool useSpring = false;

            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                StyleDelta d = parsedClass.Segments[i].Primary.Base;
                if (d.TransitionPropertyMask.HasValue)
                {
                    ushort m = d.TransitionPropertyMask.Value;
                    propsMask = (m == 0 || d.TransitionPropertyReset) ? m : (ushort)(propsMask | m);
                }

                if (d.TransitionDurationSeconds.HasValue) duration = d.TransitionDurationSeconds.Value;
                if (d.TransitionEasing is not null) easing = d.TransitionEasing;
                if (d.TransitionUseSpring.HasValue) useSpring = d.TransitionUseSpring.Value;
            }

            if (propsMask == 0)
            {
                return;
            }

            AppendIndent(indent);
            _renderBody.Append("var ").Append(tsVar).Append(" = new global::Ravia.TransitionSpec(")
                .Append(FormatTransitionPropertyMask(propsMask)).Append(", ").Append(StyleCodeEmitter.FormatFloat(duration))
                .Append(", global::Ravia.EasingCurve.").Append(easing)
                .Append(", ").Append(useSpring ? "true" : "false").AppendLine(");");
            AppendIndent(indent);
            _renderBody.Append("b.ApplyTransition(selfId, ").Append(keyArg)
                .Append(", ref ").Append(styleVar)
                .Append(", ref ").Append(fxVar)
                .Append(", ref ").Append(hasFxVar)
                .Append(", in ").Append(tsVar).AppendLine(");");
            return;
        }

        string idStr = styleId.ToString(CultureInfo.InvariantCulture);
        string tpVar = "__tp" + idStr;
        string tdVar = "__td" + idStr;
        string teVar = "__te" + idStr;
        string tspVar = "__tsp" + idStr;

        AppendIndent(indent);
        _renderBody.Append("global::Ravia.TransitionProperty ").Append(tpVar).AppendLine(" = global::Ravia.TransitionProperty.None;");
        AppendIndent(indent);
        _renderBody.Append("float ").Append(tdVar).AppendLine(" = 0.15f;");
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.EasingCurve ").Append(teVar).AppendLine(" = global::Ravia.EasingCurve.EaseInOut;");
        AppendIndent(indent);
        _renderBody.Append("bool ").Append(tspVar).AppendLine(" = false;");

        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (!seg.IsConditional)
            {
                EmitTransitionAssignments(seg.Primary.Base, tpVar, tdVar, teVar, tspVar, indent);
            }
            else
            {
                bool pHas = HasTransitionDirective(seg.Primary.Base);
                bool fHas = HasTransitionDirective(seg.FalseBranch!.Base);
                if (!pHas && !fHas)
                {
                    continue;
                }

                string cond = condVars[i]!;
                if (pHas)
                {
                    AppendIndent(indent);
                    _renderBody.Append("if (").Append(cond).AppendLine(")");
                    AppendIndent(indent);
                    _renderBody.AppendLine("{");
                    EmitTransitionAssignments(seg.Primary.Base, tpVar, tdVar, teVar, tspVar, indent + 4);
                    AppendIndent(indent);
                    _renderBody.AppendLine("}");
                }

                if (fHas)
                {
                    AppendIndent(indent);
                    _renderBody.Append(pHas ? "else" : "if (!" + cond + ")").AppendLine();
                    AppendIndent(indent);
                    _renderBody.AppendLine("{");
                    EmitTransitionAssignments(seg.FalseBranch.Base, tpVar, tdVar, teVar, tspVar, indent + 4);
                    AppendIndent(indent);
                    _renderBody.AppendLine("}");
                }
            }
        }

        AppendIndent(indent);
        _renderBody.Append("if (").Append(tpVar).AppendLine(" != global::Ravia.TransitionProperty.None)");
        AppendIndent(indent);
        _renderBody.AppendLine("{");
        AppendIndent(indent + 4);
        _renderBody.Append("var ").Append(tsVar).Append(" = new global::Ravia.TransitionSpec(")
            .Append(tpVar).Append(", ").Append(tdVar).Append(", ").Append(teVar).Append(", ").Append(tspVar).AppendLine(");");
        AppendIndent(indent + 4);
        _renderBody.Append("b.ApplyTransition(selfId, ").Append(keyArg)
            .Append(", ref ").Append(styleVar)
            .Append(", ref ").Append(fxVar)
            .Append(", ref ").Append(hasFxVar)
            .Append(", in ").Append(tsVar).AppendLine(");");
        AppendIndent(indent);
        _renderBody.AppendLine("}");
    }

    private void EmitTransitionAssignments(
        StyleDelta d,
        string tpVar,
        string tdVar,
        string teVar,
        string tspVar,
        int indent)
    {
        if (d.TransitionPropertyMask.HasValue)
        {
            ushort mask = d.TransitionPropertyMask.Value;
            AppendIndent(indent);
            if (mask == 0)
            {
                _renderBody.Append(tpVar).AppendLine(" = global::Ravia.TransitionProperty.None;");
            }
            else if (d.TransitionPropertyReset)
            {
                _renderBody.Append(tpVar).Append(" = ").Append(FormatTransitionPropertyMask(mask)).AppendLine(";");
            }
            else
            {
                _renderBody.Append(tpVar).Append(" |= ").Append(FormatTransitionPropertyMask(mask)).AppendLine(";");
            }
        }

        if (d.TransitionDurationSeconds.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(tdVar).Append(" = ").Append(StyleCodeEmitter.FormatFloat(d.TransitionDurationSeconds.Value)).AppendLine(";");
        }

        if (d.TransitionEasing is not null)
        {
            AppendIndent(indent);
            _renderBody.Append(teVar).Append(" = global::Ravia.EasingCurve.").Append(d.TransitionEasing).AppendLine(";");
        }

        if (d.TransitionUseSpring.HasValue)
        {
            AppendIndent(indent);
            _renderBody.Append(tspVar).Append(" = ").Append(d.TransitionUseSpring.Value ? "true" : "false").AppendLine(";");
        }
    }

    private void EmitPresetAnimationApplication(
        int styleId,
        ParsedClassAttribute parsedClass,
        string?[] condVars,
        string styleVar,
        string fxVar,
        string hasFxVar,
        string keyArg,
        int indent)
    {
        bool anyPreset = false;
        bool anyConditionalPreset = false;
        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            bool pHas = seg.Primary.Base.PresetAnimation is not null;
            bool fHas = seg.FalseBranch?.Base.PresetAnimation is not null;
            if (pHas || fHas)
            {
                anyPreset = true;
                if (seg.IsConditional)
                {
                    anyConditionalPreset = true;
                }
            }
        }

        if (!anyPreset)
        {
            return;
        }

        if (!anyConditionalPreset)
        {
            string? preset = null;
            for (int i = 0; i < parsedClass.Segments.Count; i++)
            {
                if (parsedClass.Segments[i].Primary.Base.PresetAnimation is { } p)
                {
                    preset = p;
                }
            }

            if (preset is null || string.Equals(preset, "None", StringComparison.Ordinal))
            {
                return;
            }

            AppendIndent(indent);
            _renderBody.Append("b.ApplyPresetAnimation(selfId, ").Append(keyArg)
                .Append(", ref ").Append(styleVar)
                .Append(", ref ").Append(fxVar)
                .Append(", ref ").Append(hasFxVar)
                .Append(", global::Ravia.PresetAnimation.").Append(preset).AppendLine(");");
            return;
        }

        string paVar = "__pa" + styleId.ToString(CultureInfo.InvariantCulture);
        AppendIndent(indent);
        _renderBody.Append("global::Ravia.PresetAnimation ").Append(paVar).AppendLine(" = global::Ravia.PresetAnimation.None;");

        for (int i = 0; i < parsedClass.Segments.Count; i++)
        {
            ClassSegment seg = parsedClass.Segments[i];
            if (!seg.IsConditional)
            {
                if (seg.Primary.Base.PresetAnimation is { } p)
                {
                    AppendIndent(indent);
                    _renderBody.Append(paVar).Append(" = global::Ravia.PresetAnimation.").Append(p).AppendLine(";");
                }
            }
            else
            {
                string? tp = seg.Primary.Base.PresetAnimation;
                string? fp = seg.FalseBranch!.Base.PresetAnimation;
                if (tp is null && fp is null)
                {
                    continue;
                }

                string cond = condVars[i]!;
                AppendIndent(indent);
                if (tp is not null && fp is not null)
                {
                    _renderBody.Append(paVar).Append(" = ").Append(cond)
                        .Append(" ? global::Ravia.PresetAnimation.").Append(tp)
                        .Append(" : global::Ravia.PresetAnimation.").Append(fp).AppendLine(";");
                }
                else if (tp is not null)
                {
                    _renderBody.Append("if (").Append(cond).Append(") { ")
                        .Append(paVar).Append(" = global::Ravia.PresetAnimation.").Append(tp).AppendLine("; }");
                }
                else
                {
                    _renderBody.Append("if (!").Append(cond).Append(") { ")
                        .Append(paVar).Append(" = global::Ravia.PresetAnimation.").Append(fp!).AppendLine("; }");
                }
            }
        }

        AppendIndent(indent);
        _renderBody.Append("if (").Append(paVar).Append(" != global::Ravia.PresetAnimation.None) { b.ApplyPresetAnimation(selfId, ")
            .Append(keyArg).Append(", ref ").Append(styleVar)
            .Append(", ref ").Append(fxVar)
            .Append(", ref ").Append(hasFxVar)
            .Append(", ").Append(paVar).AppendLine("); }");
    }

    private static bool HasTransitionDirective(StyleDelta d) =>
        d.TransitionPropertyMask.HasValue ||
        d.TransitionDurationSeconds.HasValue ||
        d.TransitionEasing is not null ||
        d.TransitionUseSpring.HasValue;

    private static string FormatTransitionPropertyMask(ushort mask)
    {
        if (mask == 0) return "global::Ravia.TransitionProperty.None";
        if (mask == 0x0Fu) return "global::Ravia.TransitionProperty.Default";
        if (mask == 0x1Fu) return "global::Ravia.TransitionProperty.All";

        var parts = new List<string>(5);
        if ((mask & 0x01u) != 0) parts.Add("global::Ravia.TransitionProperty.Colors");
        if ((mask & 0x02u) != 0) parts.Add("global::Ravia.TransitionProperty.Opacity");
        if ((mask & 0x04u) != 0) parts.Add("global::Ravia.TransitionProperty.Transform");
        if ((mask & 0x08u) != 0) parts.Add("global::Ravia.TransitionProperty.Shadow");
        if ((mask & 0x10u) != 0) parts.Add("global::Ravia.TransitionProperty.BorderRadius");
        return string.Join(" | ", parts);
    }
}
