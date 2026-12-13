using System.Globalization;
using System.Text;
using Ravia.Compiler.Parsing;

namespace Ravia.Compiler.NativeModules;

/// <summary>
/// Shared C# emission helpers deduplicated between <see cref="AppleCSharpEmitter"/> and
/// <see cref="AndroidCSharpEmitter"/>: <c>EventSubscription</c>, pooled event slots,
/// non-unsafe fallbacks, and exact-signature error stubs.
/// </summary>
internal static class NativeModuleCSharpEmitterCommon
{
    internal static void EmitNonUnsafeFallbackMembers(StringBuilder sb, NativeModuleModel model, string m)
    {
        if (model.HasEvents)
        {
            sb.AppendLine();
            sb.Append(m).AppendLine("/// <summary>Native streaming event subscription handle.</summary>");
            sb.Append(m).Append(model.AccessibilityKeyword).AppendLine(" readonly struct EventSubscription : global::System.IDisposable");
            sb.Append(m).AppendLine("{");
            sb.Append(m).AppendLine("    /// <summary>Gets the native subscription token.</summary>");
            sb.Append(m).AppendLine("    public ulong Token => 0UL;");
            sb.Append(m).AppendLine("    /// <summary>Gets whether this subscription is valid.</summary>");
            sb.Append(m).AppendLine("    public bool IsValid => false;");
            sb.Append(m).AppendLine("    /// <inheritdoc />");
            sb.Append(m).AppendLine("    public void Dispose() { }");
            sb.Append(m).AppendLine("}");
        }

        for (int i = 0; i < model.Methods.Length; i++)
        {
            NativeMethodModel method = model.Methods[i];
            if (!method.IsPartial)
            {
                continue;
            }

            sb.AppendLine();
            EmitThrowingMethodStub(sb, method, m, method.ErrorFallbackMessage ?? "AllowUnsafeBlocks=true is required for [RaviaNativeModule].");
        }

        for (int i = 0; i < model.Events.Length; i++)
        {
            NativeEventModel ev = model.Events[i];
            for (int o = 0; o < ev.Overloads.Length; o++)
            {
                NativeEventOverloadModel ov = ev.Overloads[o];
                if (!ov.IsPartial)
                {
                    continue;
                }

                sb.AppendLine();
                EmitThrowingEventStub(sb, ev, ov, m, ov.ErrorFallbackMessage ?? "AllowUnsafeBlocks=true is required for [RaviaNativeModule].");
            }
        }
    }

    internal static void EmitEventSubscriptionStruct(StringBuilder sb, NativeModuleModel model, string m, string docSummary)
    {
        sb.AppendLine();
        sb.Append(m).Append("/// <summary>").Append(docSummary).AppendLine("</summary>");
        sb.Append(m).Append(model.AccessibilityKeyword).AppendLine(" readonly struct EventSubscription : global::System.IDisposable");
        sb.Append(m).AppendLine("{");
        sb.Append(m).AppendLine("    private readonly ulong _token;");
        sb.Append(m).AppendLine("    private readonly int _eventId;");
        sb.AppendLine();
        sb.Append(m).AppendLine("    internal EventSubscription(ulong token, int eventId)");
        sb.Append(m).AppendLine("    {");
        sb.Append(m).AppendLine("        _token = token;");
        sb.Append(m).AppendLine("        _eventId = eventId;");
        sb.Append(m).AppendLine("    }");
        sb.AppendLine();
        sb.Append(m).AppendLine("    /// <summary>Gets the native generational subscription token.</summary>");
        sb.Append(m).AppendLine("    public ulong Token => _token;");
        sb.AppendLine();
        sb.Append(m).AppendLine("    /// <summary>Gets whether this subscription holds a live non-zero token.</summary>");
        sb.Append(m).AppendLine("    public bool IsValid => _token != 0UL;");
        sb.AppendLine();
        sb.Append(m).AppendLine("    /// <summary>Unsubscribes from the native stream and returns the pooled callback slot.</summary>");
        sb.Append(m).AppendLine("    public void Dispose()");
        sb.Append(m).AppendLine("    {");
        sb.Append(m).AppendLine("        if (_token == 0UL)");
        sb.Append(m).AppendLine("        {");
        sb.Append(m).AppendLine("            return;");
        sb.Append(m).AppendLine("        }");
        sb.Append(m).AppendLine("        __RaviaUnsubscribeEvent(_eventId, _token);");
        sb.Append(m).AppendLine("    }");
        sb.Append(m).AppendLine("}");
    }

    internal static void EmitEventSlotTypesAndTable(StringBuilder sb, NativeModuleModel model, NativeEventModel ev, string m)
    {
        string slotBase = "__EventSlotBase_" + ev.Name;
        string slotSimple = "__EventSlot_" + ev.Name;
        string tableField = "__eventTable_" + ev.Name;

        sb.Append(m).Append("private abstract class ").Append(slotBase).AppendLine(" : global::Ravia.NativeModules.Generated.RaviaNativeEventSlotBase");
        sb.Append(m).AppendLine("{");
        sb.Append(m).Append("    internal abstract void Invoke(");
        AppendCSharpPayloadParamDecls(sb, ev.PayloadTypes, ev.PayloadNames);
        sb.AppendLine(");");
        sb.Append(m).AppendLine("}");
        sb.AppendLine();

        bool hasSimpleOverload = false;
        bool hasGenericOverload = false;
        for (int o = 0; o < ev.Overloads.Length; o++)
        {
            if (!ev.Overloads[o].IsValid)
            {
                continue;
            }

            if (ev.Overloads[o].IsGenericState)
            {
                hasGenericOverload = true;
            }
            else
            {
                hasSimpleOverload = true;
            }
        }

        if (hasSimpleOverload)
        {
            string actionType = BuildActionType(null, ev.PayloadTypes);
            sb.Append(m).Append("private sealed class ").Append(slotSimple).Append(" : ").AppendLine(slotBase);
            sb.Append(m).AppendLine("{");
            sb.Append(m).AppendLine("    private static readonly global::System.Threading.Lock s_lock = new();");
            sb.Append(m).Append("    private static ").Append(slotSimple).AppendLine("? s_freeHead;");
            sb.Append(m).Append("    private ").Append(slotSimple).AppendLine("? _nextFree;");
            sb.Append(m).Append("    private ").Append(actionType).AppendLine("? _callback;");
            sb.AppendLine();
            sb.Append(m).Append("    internal static ").Append(slotSimple).Append(" Rent(").Append(actionType).AppendLine(" callback)");
            sb.Append(m).AppendLine("    {");
            sb.Append(m).Append("        ").Append(slotSimple).AppendLine("? slot;");
            sb.Append(m).AppendLine("        lock (s_lock)");
            sb.Append(m).AppendLine("        {");
            sb.Append(m).AppendLine("            slot = s_freeHead;");
            sb.Append(m).AppendLine("            if (slot is not null)");
            sb.Append(m).AppendLine("            {");
            sb.Append(m).AppendLine("                s_freeHead = slot._nextFree;");
            sb.Append(m).AppendLine("                slot._nextFree = null;");
            sb.Append(m).AppendLine("            }");
            sb.Append(m).AppendLine("        }");
            sb.Append(m).Append("        slot ??= new ").Append(slotSimple).AppendLine("();");
            sb.Append(m).AppendLine("        slot._callback = callback;");
            sb.Append(m).AppendLine("        return slot;");
            sb.Append(m).AppendLine("    }");
            sb.AppendLine();
            sb.Append(m).Append("    internal override void Invoke(");
            AppendCSharpPayloadParamDecls(sb, ev.PayloadTypes, ev.PayloadNames);
            sb.Append(") => _callback?.Invoke(");
            AppendCSharpPayloadArgList(sb, ev.PayloadNames, null);
            sb.AppendLine(");");
            sb.AppendLine();
            sb.Append(m).AppendLine("    internal override void ReturnToPool()");
            sb.Append(m).AppendLine("    {");
            sb.Append(m).AppendLine("        _callback = null;");
            sb.Append(m).AppendLine("        lock (s_lock)");
            sb.Append(m).AppendLine("        {");
            sb.Append(m).AppendLine("            _nextFree = s_freeHead;");
            sb.Append(m).AppendLine("            s_freeHead = this;");
            sb.Append(m).AppendLine("        }");
            sb.Append(m).AppendLine("    }");
            sb.Append(m).AppendLine("}");
            sb.AppendLine();
        }

        if (hasGenericOverload)
        {
            string actionType = BuildActionType("TState", ev.PayloadTypes);
            sb.Append(m).Append("private sealed class ").Append(slotSimple).Append("<TState> : ").AppendLine(slotBase);
            sb.Append(m).AppendLine("{");
            sb.Append(m).AppendLine("    private static readonly global::System.Threading.Lock s_lock = new();");
            sb.Append(m).Append("    private static ").Append(slotSimple).AppendLine("<TState>? s_freeHead;");
            sb.Append(m).Append("    private ").Append(slotSimple).AppendLine("<TState>? _nextFree;");
            sb.Append(m).AppendLine("    private TState _state = default!;");
            sb.Append(m).Append("    private ").Append(actionType).AppendLine("? _callback;");
            sb.AppendLine();
            sb.Append(m).Append("    internal static ").Append(slotSimple).Append("<TState> Rent(TState state, ").Append(actionType).AppendLine(" callback)");
            sb.Append(m).AppendLine("    {");
            sb.Append(m).Append("        ").Append(slotSimple).AppendLine("<TState>? slot;");
            sb.Append(m).AppendLine("        lock (s_lock)");
            sb.Append(m).AppendLine("        {");
            sb.Append(m).AppendLine("            slot = s_freeHead;");
            sb.Append(m).AppendLine("            if (slot is not null)");
            sb.Append(m).AppendLine("            {");
            sb.Append(m).AppendLine("                s_freeHead = slot._nextFree;");
            sb.Append(m).AppendLine("                slot._nextFree = null;");
            sb.Append(m).AppendLine("            }");
            sb.Append(m).AppendLine("        }");
            sb.Append(m).Append("        slot ??= new ").Append(slotSimple).AppendLine("<TState>();");
            sb.Append(m).AppendLine("        slot._state = state;");
            sb.Append(m).AppendLine("        slot._callback = callback;");
            sb.Append(m).AppendLine("        return slot;");
            sb.Append(m).AppendLine("    }");
            sb.AppendLine();
            sb.Append(m).Append("    internal override void Invoke(");
            AppendCSharpPayloadParamDecls(sb, ev.PayloadTypes, ev.PayloadNames);
            sb.Append(") => _callback?.Invoke(");
            AppendCSharpPayloadArgList(sb, ev.PayloadNames, "_state");
            sb.AppendLine(");");
            sb.AppendLine();
            sb.Append(m).AppendLine("    internal override void ReturnToPool()");
            sb.Append(m).AppendLine("    {");
            sb.Append(m).AppendLine("        _state = default!;");
            sb.Append(m).AppendLine("        _callback = null;");
            sb.Append(m).AppendLine("        lock (s_lock)");
            sb.Append(m).AppendLine("        {");
            sb.Append(m).AppendLine("            _nextFree = s_freeHead;");
            sb.Append(m).AppendLine("            s_freeHead = this;");
            sb.Append(m).AppendLine("        }");
            sb.Append(m).AppendLine("    }");
            sb.Append(m).AppendLine("}");
            sb.AppendLine();
        }

        sb.Append(m).Append("private static readonly global::Ravia.NativeModules.Generated.RaviaNativeEventTable<")
            .Append(slotBase).Append("> ").Append(tableField).Append(" = new(")
            .Append(model.EventPoolCapacity.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
        sb.AppendLine();
    }

    internal static void EmitEventSlotRentAndRegister(
        StringBuilder sb,
        NativeEventModel ev,
        NativeEventOverloadModel ov,
        string b,
        bool emitEnsureJni)
    {
        string slotBase = "__EventSlotBase_" + ev.Name;
        string slotSimple = "__EventSlot_" + ev.Name;
        string tableField = "__eventTable_" + ev.Name;

        sb.Append(b).Append("global::System.ArgumentNullException.ThrowIfNull(").Append(EscapeId(ov.CallbackParameterName)).AppendLine(");");
        if (emitEnsureJni)
        {
            sb.Append(b).AppendLine("__EnsureJniInitialized();");
        }

        if (ov.IsGenericState)
        {
            string stateTypeArg = ov.IsStateNullable ? ov.StateTypeParameterName + "?" : ov.StateTypeParameterName!;
            sb.Append(b).Append(slotBase).Append(" __slot = ").Append(slotSimple).Append('<').Append(stateTypeArg)
                .Append(">.Rent(").Append(EscapeId(ov.StateParameterName!)).Append(", ").Append(EscapeId(ov.CallbackParameterName)).AppendLine(");");
        }
        else
        {
            sb.Append(b).Append(slotBase).Append(" __slot = ").Append(slotSimple).Append(".Rent(")
                .Append(EscapeId(ov.CallbackParameterName)).AppendLine(");");
        }

        sb.Append(b).Append("ulong __token = ").Append(tableField).AppendLine(".Register(__slot);");
    }

    internal static void EmitMethodSignatureHeader(StringBuilder sb, NativeMethodModel method, string indent)
    {
        string retType = method.IsAsync
            ? method.ReturnType.Kind == NativeTypeKind.Void
                ? "global::System.Threading.Tasks.ValueTask"
                : $"global::System.Threading.Tasks.ValueTask<{method.ReturnType.CSharpTypeName}>"
            : method.ReturnType.CSharpTypeName;

        sb.Append(indent).Append(method.AccessibilityKeyword).Append(' ').Append(method.ExtraModifiers).Append("partial ").Append(retType).Append(' ').Append(EscapeId(method.Name)).Append('(');
        for (int i = 0; i < method.Parameters.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            NativeParameterModel p = method.Parameters[i];
            if (p.IsScoped)
            {
                sb.Append("scoped ");
            }

            sb.Append(p.Type.CSharpTypeName).Append(' ').Append(EscapeId(p.Name));
        }

        sb.AppendLine(")");
    }

    internal static void EmitEventOverloadHeader(StringBuilder sb, NativeEventModel ev, NativeEventOverloadModel ov, string indent)
    {
        string? stateTypeRef = ov.IsGenericState
            ? (ov.IsStateNullable ? ov.StateTypeParameterName + "?" : ov.StateTypeParameterName)
            : null;
        sb.Append(indent).Append(ov.AccessibilityKeyword).Append(' ').Append(ov.ExtraModifiers).Append("partial EventSubscription ").Append(EscapeId(ev.Name));
        if (ov.IsGenericState)
        {
            sb.Append('<').Append(ov.StateTypeParameterName).Append('>');
        }

        sb.Append('(');
        bool first = true;
        for (int i = 0; i < ov.LeadingParameters.Length; i++)
        {
            if (!first)
            {
                sb.Append(", ");
            }

            first = false;
            NativeParameterModel p = ov.LeadingParameters[i];
            if (p.IsScoped)
            {
                sb.Append("scoped ");
            }

            sb.Append(p.Type.CSharpTypeName).Append(' ').Append(EscapeId(p.Name));
        }

        if (ov.IsGenericState)
        {
            if (!first)
            {
                sb.Append(", ");
            }

            first = false;
            sb.Append(stateTypeRef).Append(' ').Append(EscapeId(ov.StateParameterName!));
        }

        if (!first)
        {
            sb.Append(", ");
        }

        sb.Append(BuildActionType(stateTypeRef, ev.PayloadTypes))
            .Append(' ').Append(EscapeId(ov.CallbackParameterName)).Append(')');
        if (!string.IsNullOrEmpty(ov.StateTypeParameterConstraints))
        {
            sb.Append(ov.StateTypeParameterConstraints);
        }

        sb.AppendLine();
    }

    internal static void EmitThrowingMethodStub(StringBuilder sb, NativeMethodModel method, string indent, string reason)
    {
        if (!string.IsNullOrEmpty(method.ErrorFallbackSignature))
        {
            sb.Append(indent).AppendLine(method.ErrorFallbackSignature);
        }
        else
        {
            EmitMethodSignatureHeader(sb, method, indent);
        }

        sb.Append(indent).Append("    => throw new global::System.NotSupportedException(\"")
            .Append(NativeModuleRuntimeSupportSource.EscapeCSharpString(reason)).AppendLine("\");");
    }

    internal static void EmitThrowingEventStub(StringBuilder sb, NativeEventModel ev, NativeEventOverloadModel ov, string indent, string reason)
    {
        if (!string.IsNullOrEmpty(ov.ErrorFallbackSignature))
        {
            sb.Append(indent).AppendLine(ov.ErrorFallbackSignature);
        }
        else
        {
            EmitEventOverloadHeader(sb, ev, ov, indent);
        }

        sb.Append(indent).Append("    => throw new global::System.NotSupportedException(\"")
            .Append(NativeModuleRuntimeSupportSource.EscapeCSharpString(reason)).AppendLine("\");");
    }

    internal static string BuildActionType(string? stateTypeName, EquatableArray<NativeTypeModel> payloads)
    {
        if (stateTypeName is null && payloads.IsEmpty)
        {
            return "global::System.Action";
        }

        var sb = new StringBuilder(64);
        sb.Append("global::System.Action<");
        bool first = true;
        if (stateTypeName is not null)
        {
            sb.Append(stateTypeName);
            first = false;
        }

        for (int i = 0; i < payloads.Length; i++)
        {
            if (!first)
            {
                sb.Append(", ");
            }

            first = false;
            sb.Append(payloads[i].CSharpTypeName);
        }

        sb.Append('>');
        return sb.ToString();
    }

    internal static void AppendCSharpPayloadParamDecls(StringBuilder sb, EquatableArray<NativeTypeModel> types, EquatableArray<string> names)
    {
        for (int i = 0; i < types.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(types[i].CSharpTypeName).Append(' ').Append(names[i]);
        }
    }

    internal static void AppendCSharpPayloadArgList(StringBuilder sb, EquatableArray<string> names, string? leadingState)
    {
        bool first = true;
        if (leadingState is not null)
        {
            sb.Append(leadingState);
            first = false;
        }

        for (int i = 0; i < names.Length; i++)
        {
            if (!first)
            {
                sb.Append(", ");
            }

            first = false;
            sb.Append(names[i]);
        }
    }

    internal static string EscapeId(string name) => "@" + name;
}
