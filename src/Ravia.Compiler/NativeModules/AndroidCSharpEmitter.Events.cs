using System.Globalization;
using System.Text;

namespace Ravia.Compiler.NativeModules;

internal static partial class AndroidCSharpEmitter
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
        string cbName = "__JniOnEvent_" + ev.Name;

        NativeModuleCSharpEmitterCommon.EmitEventSlotTypesAndTable(sb, model, ev, m);

        bool hasStringPayload = false;
        for (int i = 0; i < ev.PayloadTypes.Length; i++)
        {
            if (ev.PayloadTypes[i].Kind == NativeTypeKind.String)
            {
                hasStringPayload = true;
                break;
            }
        }

        // Raw JNI [UnmanagedCallersOnly] event callback trampoline.
        sb.Append(m).AppendLine("[global::System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = new[] { typeof(global::System.Runtime.CompilerServices.CallConvCdecl) })]");
        sb.Append(m).Append("private static void ").Append(cbName).Append("(nint env, nint clazz, long rawToken");
        for (int i = 0; i < ev.PayloadTypes.Length; i++)
        {
            NativeTypeModel pt = ev.PayloadTypes[i];
            sb.Append(", ").Append(pt.Kind == NativeTypeKind.String ? "nint" : GetJniCallbackCSharpParamType(pt))
                .Append(' ').Append(ev.PayloadNames[i]);
        }

        sb.AppendLine(")");
        sb.Append(m).AppendLine("{");
        sb.Append(m).AppendLine("    try");
        sb.Append(m).AppendLine("    {");
        if (!hasStringPayload)
        {
            sb.Append(m).AppendLine("        _ = env;");
        }

        sb.Append(m).AppendLine("        _ = clazz;");
        sb.Append(m).Append("        if (!").Append(tableField).Append(".TryEnterInvoke(unchecked((ulong)rawToken), out ").Append(slotBase).AppendLine("? slot)) { return; }");
        sb.Append(m).AppendLine("        try");
        sb.Append(m).AppendLine("        {");
        if (hasStringPayload)
        {
            for (int i = 0; i < ev.PayloadTypes.Length; i++)
            {
                NativeTypeModel pt = ev.PayloadTypes[i];
                if (pt.Kind == NativeTypeKind.String)
                {
                    string n = ev.PayloadNames[i];
                    sb.Append(m).Append(pt.IsNullable ? "            string? __d_" : "            string __d_")
                        .Append(n).Append(pt.IsNullable ? " = null;" : " = string.Empty;").AppendLine();
                }
            }

            sb.Append(m).AppendLine("            if (env != 0)");
            sb.Append(m).AppendLine("            {");
            sb.Append(m).AppendLine("                var __jt = new global::Java.Interop.JniTransition(env);");
            sb.Append(m).AppendLine("                try");
            sb.Append(m).AppendLine("                {");
            for (int i = 0; i < ev.PayloadTypes.Length; i++)
            {
                NativeTypeModel pt = ev.PayloadTypes[i];
                if (pt.Kind == NativeTypeKind.String)
                {
                    string n = ev.PayloadNames[i];
                    if (pt.IsNullable)
                    {
                        sb.Append(m).Append("                    if (").Append(n).Append(" != 0) { __d_").Append(n)
                            .Append(" = global::Android.Runtime.JNIEnv.GetString(").Append(n)
                            .AppendLine(", global::Android.Runtime.JniHandleOwnership.DoNotTransfer); }");
                    }
                    else
                    {
                        sb.Append(m).Append("                    if (").Append(n).Append(" != 0) { __d_").Append(n)
                            .Append(" = global::Android.Runtime.JNIEnv.GetString(").Append(n)
                            .AppendLine(", global::Android.Runtime.JniHandleOwnership.DoNotTransfer) ?? string.Empty; }");
                    }
                }
            }

            sb.Append(m).AppendLine("                }");
            sb.Append(m).AppendLine("                finally");
            sb.Append(m).AppendLine("                {");
            sb.Append(m).AppendLine("                    __jt.Dispose();");
            sb.Append(m).AppendLine("                }");
            sb.Append(m).AppendLine("            }");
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
            sb.Append(pt.Kind == NativeTypeKind.String ? "__d_" + n : ConvertFromJniCallbackParam(pt, n));
        }

        sb.AppendLine(");");
        sb.Append(m).AppendLine("        }");
        sb.Append(m).AppendLine("        finally { slot.ExitInvoke(); }");
        sb.Append(m).AppendLine("    }");
        sb.Append(m).AppendLine("    catch { }");
        sb.Append(m).AppendLine("}");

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
            NativeModuleCSharpEmitterCommon.EmitEventSlotRentAndRegister(sb, ev, ov, b, emitEnsureJni: true);
            sb.Append(b).AppendLine("unsafe");
            sb.Append(b).AppendLine("{");
            string ub = b + "    ";
            List<NativeParameterModel> leading = CollectNonCtParams(ov.LeadingParameters);
            EmitJniParamLocals(sb, leading, ub);
            sb.Append(ub).AppendLine("try");
            sb.Append(ub).AppendLine("{");
            string tb = ub + "    ";
            EmitJniParamConversion(sb, leading, tb);
            EmitJniArgsArray(sb, leading, leadingToken: "unchecked((long)__token)", tb);
            sb.Append(tb).Append("global::Java.Interop.JniEnvironment.StaticMethods.CallStaticVoidMethod(__jniClassRef, __mid_Sub_").Append(ev.Name).AppendLine("!, __args);");
            sb.Append(ub).AppendLine("}");
            sb.Append(ub).AppendLine("catch (global::Java.Lang.Throwable __ex)");
            sb.Append(ub).AppendLine("{");
            sb.Append(ub).Append("    if (").Append(tableField).Append(".TryRemove(__token, out ").Append(slotBase).AppendLine("? __removed)) { __removed.MarkDisposed(); }");
            sb.Append(ub).AppendLine("    throw new global::Ravia.RaviaNativeModuleException(-1, __ex.Message ?? \"Native Android event subscribe failed.\", __ex);");
            sb.Append(ub).AppendLine("}");
            sb.Append(ub).AppendLine("catch");
            sb.Append(ub).AppendLine("{");
            sb.Append(ub).Append("    if (").Append(tableField).Append(".TryRemove(__token, out ").Append(slotBase).AppendLine("? __removed)) { __removed.MarkDisposed(); }");
            sb.Append(ub).AppendLine("    throw;");
            sb.Append(ub).AppendLine("}");
            sb.Append(ub).AppendLine("finally");
            sb.Append(ub).AppendLine("{");
            EmitJniParamCleanup(sb, leading, ub + "    ");
            sb.Append(ub).AppendLine("}");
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

        sb.Append(m).AppendLine("private static unsafe void __RaviaUnsubscribeEvent(int eventId, ulong token)");
        sb.Append(m).AppendLine("{");
        if (!hasValidEvent)
        {
            sb.Append(m).AppendLine("    _ = eventId;");
            sb.Append(m).AppendLine("    _ = token;");
            sb.Append(m).AppendLine("}");
            return;
        }

        sb.Append(m).AppendLine("    __EnsureJniInitialized();");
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
            sb.Append(m).Append("            if (!__eventTable_").Append(ev.Name).Append(".TryRemove(token, out __EventSlotBase_").Append(ev.Name).AppendLine("? slot)) { return; }");
            sb.Append(m).AppendLine("            try");
            sb.Append(m).AppendLine("            {");
            sb.Append(m).AppendLine("                global::Java.Interop.JniArgumentValue* __args = stackalloc global::Java.Interop.JniArgumentValue[1];");
            sb.Append(m).AppendLine("                __args[0] = new global::Java.Interop.JniArgumentValue(unchecked((long)token));");
            sb.Append(m).Append("                global::Java.Interop.JniEnvironment.StaticMethods.CallStaticVoidMethod(__jniClassRef, __mid_Unsub_").Append(ev.Name).AppendLine("!, __args);");
            sb.Append(m).AppendLine("            }");
            sb.Append(m).AppendLine("            catch (global::Java.Lang.Throwable) { }");
            sb.Append(m).AppendLine("            finally { slot.MarkDisposed(); }");
            sb.Append(m).AppendLine("            return;");
            sb.Append(m).AppendLine("        }");
        }

        sb.Append(m).AppendLine("    }");
        sb.Append(m).AppendLine("}");
    }
}
