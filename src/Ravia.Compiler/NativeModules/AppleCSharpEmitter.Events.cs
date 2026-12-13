using System.Globalization;
using System.Text;

namespace Ravia.Compiler.NativeModules;

internal static partial class AppleCSharpEmitter
{
    private static void EmitEventGroup(StringBuilder sb, NativeModuleModel model, NativeEventModel ev, string m)
    {
        if (!ev.IsValid)
        {
            for (int o = 0; o < ev.Overloads.Length; o++)
            {
                if (ev.Overloads[o].IsPartial)
                {
                    NativeModuleCSharpEmitterCommon.EmitThrowingEventStub(
                        sb,
                        ev,
                        ev.Overloads[o],
                        m,
                        ev.Overloads[o].ErrorFallbackMessage ?? "Invalid [RaviaNativeEvent].");
                }
            }

            return;
        }

        string slotBase = "__EventSlotBase_" + ev.Name;
        string tableField = "__eventTable_" + ev.Name;
        string cbName = "__OnEvent_" + ev.Name;
        string subNative = "__Native_Sub_" + ev.Name;
        string unsubNative = "__Native_Unsub_" + ev.Name;

        // 1. Non-generic slot base + pooled slots + event table.
        NativeModuleCSharpEmitterCommon.EmitEventSlotTypesAndTable(sb, model, ev, m);

        // 2. Non-generic [UnmanagedCallersOnly] trampoline.
        sb.Append(m).AppendLine("[global::System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = new[] { typeof(global::System.Runtime.CompilerServices.CallConvCdecl) })]");
        sb.Append(m).Append("private static unsafe void ").Append(cbName).Append("(ulong token");
        for (int i = 0; i < ev.PayloadTypes.Length; i++)
        {
            NativeTypeModel pt = ev.PayloadTypes[i];
            if (pt.Kind == NativeTypeKind.String)
            {
                sb.Append(", byte* ").Append(ev.PayloadNames[i]).Append("Ptr, int ").Append(ev.PayloadNames[i]).Append("Len");
            }
            else
            {
                sb.Append(", ").Append(GetAppleCReturnType(pt)).Append(' ').Append(ev.PayloadNames[i]);
            }
        }

        sb.AppendLine(")");
        sb.Append(m).AppendLine("{");
        sb.Append(m).AppendLine("    try");
        sb.Append(m).AppendLine("    {");
        sb.Append(m).Append("        if (!").Append(tableField).Append(".TryEnterInvoke(token, out ").Append(slotBase).AppendLine("? slot))");
        sb.Append(m).AppendLine("        {");
        sb.Append(m).AppendLine("            return;");
        sb.Append(m).AppendLine("        }");
        sb.Append(m).AppendLine("        try");
        sb.Append(m).AppendLine("        {");
        for (int i = 0; i < ev.PayloadTypes.Length; i++)
        {
            NativeTypeModel pt = ev.PayloadTypes[i];
            if (pt.Kind == NativeTypeKind.String)
            {
                string n = ev.PayloadNames[i];
                if (pt.IsNullable)
                {
                    sb.Append(m).Append("            string? __d_").Append(n).Append(" = ").Append(n).Append("Len < 0 ? null : (")
                        .Append(n).Append("Ptr == null || ").Append(n).Append("Len == 0 ? string.Empty : global::System.Text.Encoding.UTF8.GetString(")
                        .Append(n).Append("Ptr, ").Append(n).AppendLine("Len));");
                }
                else
                {
                    sb.Append(m).Append("            string __d_").Append(n).Append(" = (").Append(n).Append("Ptr == null || ")
                        .Append(n).Append("Len <= 0) ? string.Empty : global::System.Text.Encoding.UTF8.GetString(")
                        .Append(n).Append("Ptr, ").Append(n).AppendLine("Len);");
                }
            }
        }

        sb.Append(m).Append("            slot.Invoke(");
        for (int i = 0; i < ev.PayloadTypes.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            NativeTypeModel pt = ev.PayloadTypes[i];
            string n = ev.PayloadNames[i];
            sb.Append(pt.Kind == NativeTypeKind.String ? "__d_" + n : ConvertFromAppleCReturn(pt, n));
        }

        sb.AppendLine(");");
        sb.Append(m).AppendLine("        }");
        sb.Append(m).AppendLine("        finally");
        sb.Append(m).AppendLine("        {");
        sb.Append(m).AppendLine("            slot.ExitInvoke();");
        sb.Append(m).AppendLine("        }");
        sb.Append(m).AppendLine("    }");
        sb.Append(m).AppendLine("    catch");
        sb.Append(m).AppendLine("    {");
        sb.Append(m).AppendLine("    }");
        sb.Append(m).AppendLine("}");
        sb.AppendLine();

        // 3. Blittable subscribe/unsubscribe extern declarations.
        string cbFnPtrType = BuildAppleEventCallbackFnPtrType(ev.PayloadTypes);
        sb.Append(m).AppendLine("#pragma warning disable SYSLIB1054");
        sb.Append(m)
            .Append("[global::System.Runtime.InteropServices.DllImport(\"")
            .Append(NativeModuleRuntimeSupportSource.EscapeCSharpString(model.AppleLibrary))
            .Append("\", EntryPoint = \"")
            .Append(NativeModuleRuntimeSupportSource.EscapeCSharpString(ev.SubscribeEntryPoint))
            .AppendLine("\", ExactSpelling = true, CallingConvention = global::System.Runtime.InteropServices.CallingConvention.Cdecl)]");
        sb.Append(m).Append("private static unsafe extern void ").Append(subNative).Append('(');
        AppendAppleExternParamList(sb, ev.LeadingParameters, includeToken: true, extraCallback: cbFnPtrType + " __callback");
        sb.AppendLine(");");
        sb.Append(m)
            .Append("[global::System.Runtime.InteropServices.DllImport(\"")
            .Append(NativeModuleRuntimeSupportSource.EscapeCSharpString(model.AppleLibrary))
            .Append("\", EntryPoint = \"")
            .Append(NativeModuleRuntimeSupportSource.EscapeCSharpString(ev.UnsubscribeEntryPoint))
            .AppendLine("\", ExactSpelling = true, CallingConvention = global::System.Runtime.InteropServices.CallingConvention.Cdecl)]");
        sb.Append(m).Append("private static extern void ").Append(unsubNative).AppendLine("(ulong __token);");
        sb.Append(m).AppendLine("#pragma warning restore SYSLIB1054");

        // 4. Emit each partial overload.
        for (int o = 0; o < ev.Overloads.Length; o++)
        {
            NativeEventOverloadModel ov = ev.Overloads[o];
            if (!ov.IsPartial)
            {
                continue;
            }

            sb.AppendLine();
            if (!ov.IsValid)
            {
                NativeModuleCSharpEmitterCommon.EmitThrowingEventStub(
                    sb,
                    ev,
                    ov,
                    m,
                    ov.ErrorFallbackMessage ?? "Invalid [RaviaNativeEvent] overload.");
                continue;
            }

            NativeModuleCSharpEmitterCommon.EmitEventOverloadHeader(sb, ev, ov, m);
            sb.Append(m).AppendLine("{");
            string b = m + "    ";
            if (!model.SkipDllImportResolver)
            {
                sb.Append(b).AppendLine("_ = __raviaResolverInit;");
            }

            NativeModuleCSharpEmitterCommon.EmitEventSlotRentAndRegister(sb, ev, ov, b, emitEnsureJni: false);
            sb.Append(b).AppendLine("unsafe");
            sb.Append(b).AppendLine("{");
            string ub = b + "    ";
            var stringParams = new List<NativeParameterModel>();
            var spanParams = new List<NativeParameterModel>();
            CollectMarshaledParams(ov.LeadingParameters, stringParams, spanParams);
            EmitStringParamDecls(sb, stringParams, ub);
            sb.Append(ub).AppendLine("try");
            sb.Append(ub).AppendLine("{");
            EmitStringParamEncode(sb, stringParams, ub + "    ");
            string cur = OpenFixedBlocks(sb, stringParams, spanParams, ub + "    ");
            sb.Append(cur).Append(subNative).Append('(');
            AppendAppleCallArgs(sb, ov.LeadingParameters, leadingToken: "__token", trailingArgs: "&" + cbName);
            sb.AppendLine(");");
            _ = CloseFixedBlocks(sb, stringParams, spanParams, cur);
            sb.Append(ub).AppendLine("}");
            sb.Append(ub).AppendLine("catch");
            sb.Append(ub).AppendLine("{");
            sb.Append(ub).Append("    if (").Append(tableField).Append(".TryRemove(__token, out ").Append(slotBase).AppendLine("? __removed))");
            sb.Append(ub).AppendLine("    {");
            sb.Append(ub).AppendLine("        __removed.MarkDisposed();");
            sb.Append(ub).AppendLine("    }");
            sb.Append(ub).AppendLine("    throw;");
            sb.Append(ub).AppendLine("}");
            if (stringParams.Count > 0)
            {
                sb.Append(ub).AppendLine("finally");
                sb.Append(ub).AppendLine("{");
                EmitStringParamCleanup(sb, stringParams, ub + "    ");
                sb.Append(ub).AppendLine("}");
            }

            sb.Append(b).AppendLine("}");
            sb.Append(b).Append("return new EventSubscription(__token, ").Append(ev.EventId.ToString(CultureInfo.InvariantCulture)).AppendLine(");");
            sb.Append(m).AppendLine("}");
        }
    }

    private static void EmitEventUnsubscribeRouter(StringBuilder sb, NativeModuleModel model, string m)
    {
        bool hasValidEvent = false;
        for (int i = 0; i < model.Events.Length; i++)
        {
            if (model.Events[i].IsValid)
            {
                hasValidEvent = true;
                break;
            }
        }

        sb.Append(m).AppendLine("private static void __RaviaUnsubscribeEvent(int eventId, ulong token)");
        sb.Append(m).AppendLine("{");
        if (!hasValidEvent)
        {
            sb.Append(m).AppendLine("    _ = eventId;");
            sb.Append(m).AppendLine("    _ = token;");
            sb.Append(m).AppendLine("}");
            return;
        }

        sb.Append(m).AppendLine("    switch (eventId)");
        sb.Append(m).AppendLine("    {");
        for (int i = 0; i < model.Events.Length; i++)
        {
            NativeEventModel ev = model.Events[i];
            if (!ev.IsValid)
            {
                continue;
            }

            sb.Append(m).Append("        case ").Append(ev.EventId.ToString(CultureInfo.InvariantCulture)).AppendLine(":");
            sb.Append(m).AppendLine("        {");
            sb.Append(m).Append("            if (!__eventTable_").Append(ev.Name).Append(".TryRemove(token, out __EventSlotBase_").Append(ev.Name).AppendLine("? slot))");
            sb.Append(m).AppendLine("            {");
            sb.Append(m).AppendLine("                return;");
            sb.Append(m).AppendLine("            }");
            sb.Append(m).AppendLine("            try");
            sb.Append(m).AppendLine("            {");
            sb.Append(m).Append("                __Native_Unsub_").Append(ev.Name).AppendLine("(token);");
            sb.Append(m).AppendLine("            }");
            sb.Append(m).AppendLine("            finally");
            sb.Append(m).AppendLine("            {");
            sb.Append(m).AppendLine("                slot.MarkDisposed();");
            sb.Append(m).AppendLine("            }");
            sb.Append(m).AppendLine("            return;");
            sb.Append(m).AppendLine("        }");
        }

        sb.Append(m).AppendLine("    }");
        sb.Append(m).AppendLine("}");
    }
}
