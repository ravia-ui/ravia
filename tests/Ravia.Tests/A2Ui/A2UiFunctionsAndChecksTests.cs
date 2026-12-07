using System.Diagnostics;
using Ravia.A2Ui;
using Xunit;

namespace Ravia.Tests.A2Ui;

public sealed class A2UiFunctionsAndChecksTests
{
    private static A2UiEvalContext CreateContext(
        A2UiDataModel dm,
        A2UiInvocationOrigin origin = A2UiInvocationOrigin.PassiveExpression,
        A2UiSurfaceOptions? options = null,
        A2UiFunctionRegistry? customRegistry = null)
    {
        A2UiFunctionRegistry reg = customRegistry ?? A2UiCatalogRegistry.BasicDefault.Functions;
        return new A2UiEvalContext(dm, reg, A2UiLimits.Default, options ?? A2UiSurfaceOptions.Default, null, origin, 0);
    }

    [Fact]
    public void MustFail3_All14BasicCatalogFunctions_AndInvariantGlobalizationFormatting()
    {
        var dm = new A2UiDataModel();
        dm.TrySetScalar("/name", A2UiValue.FromString("Jane"), out _);
        dm.TrySetScalar("/email", A2UiValue.FromString("jane@example.com"), out _);
        dm.TrySetScalar("/badEmail", A2UiValue.FromString("not-an-email"), out _);
        dm.TrySetScalar("/amount", A2UiValue.FromNumber(1234.5), out _);
        dm.TrySetScalar("/count", A2UiValue.FromNumber(1), out _);
        dm.TrySetScalar("/date", A2UiValue.FromString("2026-12-07T15:45:00Z"), out _);

        Uri? openedUri = null;
        var opts = new A2UiSurfaceOptions { OpenUrlHandler = u => { openedUri = u; return true; } };
        A2UiEvalContext passive = CreateContext(dm, A2UiInvocationOrigin.PassiveExpression, opts);
        A2UiEvalContext userCtx = CreateContext(dm, A2UiInvocationOrigin.UserGesture, opts);

        // 1. required
        Assert.True(EvalCall("required", [Arg("value", Path("/name"))], passive).ToBoolean(dm));
        Assert.False(EvalCall("required", [Arg("value", Lit(""))], passive).ToBoolean(dm));

        // 2. regex + ReDoS protection (< 200 ms)
        Assert.True(EvalCall("regex", [Arg("value", Lit("LH454")), Arg("pattern", Lit("^[A-Z]{2}[0-9]{3}$"))], passive).ToBoolean(dm));
        Assert.False(EvalCall("regex", [Arg("value", Lit("123")), Arg("pattern", Lit("^[A-Z]{2}[0-9]{3}$"))], passive).ToBoolean(dm));

        var sw = Stopwatch.StartNew();
        _ = EvalCall("regex", [Arg("value", Lit(new string('a', 40) + "!")), Arg("pattern", Lit("^(a+)+$"))], passive);
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 200, $"ReDoS regex took {sw.ElapsedMilliseconds} ms");

        // 3. length
        Assert.True(EvalCall("length", [Arg("value", Path("/name")), Arg("min", Num(2)), Arg("max", Num(10))], passive).ToBoolean(dm));
        Assert.False(EvalCall("length", [Arg("value", Path("/name")), Arg("min", Num(10))], passive).ToBoolean(dm));

        // 4. numeric
        Assert.True(EvalCall("numeric", [Arg("value", Path("/amount")), Arg("min", Num(0)), Arg("max", Num(5000))], passive).ToBoolean(dm));
        Assert.False(EvalCall("numeric", [Arg("value", Lit("abc"))], passive).ToBoolean(dm));

        // 5. email
        Assert.True(EvalCall("email", [Arg("value", Path("/email"))], passive).ToBoolean(dm));
        Assert.False(EvalCall("email", [Arg("value", Path("/badEmail"))], passive).ToBoolean(dm));

        // 6. formatString (with escaped \${literal}, ${/path}, and inline ${fn(...)})
        A2UiFunctionResult fmtStr = EvalCall(
            "formatString",
            [Arg("value", Lit(@"Hello ${/name}, escaped \${keep}, total ${formatCurrency(value: /amount, currency: 'EUR')}"))],
            passive);
        Assert.Equal("Hello Jane, escaped ${keep}, total €1,234.50", fmtStr.Value.StringValue);

        // 7. formatNumber
        A2UiFunctionResult fmtNum = EvalCall(
            "formatNumber",
            [Arg("value", Path("/amount")), Arg("decimals", Num(2)), Arg("grouping", Bool(true)), Arg("locale", Lit("xx-NONEXISTENT"))],
            passive);
        Assert.Equal("1,234.50", fmtNum.Value.StringValue);

        // 8. formatCurrency (ISO 4217 fallback under invariant culture)
        A2UiFunctionResult fmtUsd = EvalCall("formatCurrency", [Arg("value", Path("/amount")), Arg("currency", Lit("USD"))], passive);
        Assert.Equal("$1,234.50", fmtUsd.Value.StringValue);
        A2UiFunctionResult fmtJpy = EvalCall("formatCurrency", [Arg("value", Num(5000)), Arg("currency", Lit("JPY"))], passive);
        Assert.Equal("¥5,000", fmtJpy.Value.StringValue);

        // 9. formatDate
        A2UiFunctionResult fmtDateShort = EvalCall("formatDate", [Arg("value", Path("/date")), Arg("format", Lit("short"))], passive);
        Assert.Equal("2026-12-07", fmtDateShort.Value.StringValue);
        A2UiFunctionResult fmtDateMed = EvalCall("formatDate", [Arg("value", Path("/date")), Arg("format", Lit("medium"))], passive);
        Assert.Equal("Dec 7, 2026", fmtDateMed.Value.StringValue);

        // 10. pluralize
        A2UiFunctionResult plurOne = EvalCall("pluralize", [Arg("value", Path("/count")), Arg("one", Lit("1 seat")), Arg("other", Lit("seats"))], passive);
        Assert.Equal("1 seat", plurOne.Value.StringValue);
        A2UiFunctionResult plurOther = EvalCall("pluralize", [Arg("value", Num(3)), Arg("one", Lit("1 seat")), Arg("other", Lit("many seats"))], passive);
        Assert.Equal("many seats", plurOther.Value.StringValue);

        // 11-13. and / or / not coercing ValidationResult seamlessly
        A2UiDynamicValue reqCall = A2UiDynamicValue.FromCall(new A2UiFunctionCall("required", null, [Arg("value", Path("/name"))]));
        A2UiDynamicValue badEmailCall = A2UiDynamicValue.FromCall(new A2UiFunctionCall("email", null, [Arg("value", Path("/badEmail"))]));
        A2UiDynamicValue goodEmailCall = A2UiDynamicValue.FromCall(new A2UiFunctionCall("email", null, [Arg("value", Path("/email"))]));

        Assert.True(EvalCall("and", [Arg("values", A2UiDynamicValue.FromDynamicList([reqCall, goodEmailCall]))], passive).ToBoolean(dm));
        Assert.False(EvalCall("and", [Arg("values", A2UiDynamicValue.FromDynamicList([reqCall, badEmailCall]))], passive).ToBoolean(dm));
        Assert.True(EvalCall("or", [Arg("values", A2UiDynamicValue.FromDynamicList([badEmailCall, reqCall]))], passive).ToBoolean(dm));
        Assert.True(EvalCall("not", [Arg("value", badEmailCall)], passive).ToBoolean(dm));

        // 14. openUrl succeeds under UserGesture with https://
        A2UiFunctionResult openOk = EvalCall("openUrl", [Arg("url", Lit("https://a2ui.org/docs"))], userCtx);
        Assert.False(openOk.HasError);
        Assert.True(openOk.Value.BoolValue);
        Assert.Equal("https://a2ui.org/docs", openedUri?.AbsoluteUri);
    }

    [Fact]
    public void MustFail4_SecurityGates_AllowedCallers_UserActivation_AndUrlPolicy()
    {
        var outbound = new List<A2UiClientMessage>();
        var catalog = new A2UiCatalogBuilder()
            .AddBasicCatalog()
            .AddFunction(new AgentOnlyTestFunction())
            .Build();
        var session = new A2UiSession(catalog);
        session.ClientMessageProduced += m => outbound.Add(m);
        session.IngestMessage("""{"version":"1.0","createSurface":{"surfaceId":"sec"}}"""u8);

        // 1. callRendererFunction blocked on openUrl (RendererOnly + RequiresUserActivation)
        Assert.True(session.IngestMessage("""
        {"version":"1.0","callRendererFunction":{"surfaceId":"sec","functionCallId":"fc_sec1","call":{"@call":"openUrl","args":{"url":"https://evil.example"}}}}
        """u8));
        A2UiClientMessage resp1 = Assert.Single(outbound);
        Assert.True(resp1.HasError);
        Assert.Equal(A2UiErrorCode.UnauthorizedCaller, resp1.Error.Code);

        // 2. callRendererFunction blocked on AgentOnly function
        outbound.Clear();
        Assert.True(session.IngestMessage("""
        {"version":"1.0","callRendererFunction":{"surfaceId":"sec","functionCallId":"fc_sec2","call":{"@call":"serverSecret","args":{}}}}
        """u8));
        A2UiClientMessage resp2 = Assert.Single(outbound);
        Assert.True(resp2.HasError);
        Assert.Equal(A2UiErrorCode.UnauthorizedCaller, resp2.Error.Code);

        // 3. Passive @call blocked on openUrl (UserActivationRequired)
        var dm = new A2UiDataModel();
        A2UiEvalContext passive = CreateContext(dm, A2UiInvocationOrigin.PassiveExpression);
        A2UiFunctionResult passiveOpen = EvalCall("openUrl", [Arg("url", Lit("https://a2ui.org"))], passive);
        Assert.True(passiveOpen.HasError);
        Assert.Equal(A2UiErrorCode.UserActivationRequired, passiveOpen.Error.Code);

        // 4. A2UiUrlPolicy blocks file://, javascript:, data:, raw local paths, and traversal asset://
        var policy = new A2UiUrlPolicy()
            .RegisterAssetPackage("Ravia.Tests", typeof(A2UiFunctionsAndChecksTests).Assembly);

        Assert.False(policy.TryResolveImageSource("file:///etc/passwd", out _));
        Assert.False(policy.TryResolveImageSource("/etc/passwd", out _));
        Assert.False(policy.TryResolveImageSource("javascript:alert(1)", out _));
        Assert.False(policy.TryResolveImageSource("data:image/png;base64,AA==", out _));
        Assert.False(policy.TryResolveImageSource("asset://Ravia.Tests/../secret.png", out _));
        Assert.False(policy.TryResolveImageSource("asset://UnregisteredPkg/logo.png", out _));
        Assert.True(policy.TryResolveImageSource("https://cdn.example.com/photo.png", out ImageSource httpsSrc));
        Assert.Equal(ImageSourceKind.Uri, httpsSrc.Kind);

        Assert.False(policy.TryValidateMediaUrl("file:///tmp/video.mp4", out _));
        Assert.False(policy.TryValidateMediaUrl("/tmp/video.mp4", out _));
        Assert.True(policy.TryValidateMediaUrl("https://cdn.example.com/clip.mp4", out _));
    }

    private static A2UiFunctionResult EvalCall(string name, A2UiNamedArg[] args, A2UiEvalContext ctx) =>
        A2UiExpressionEvaluator.EvaluateCall(new A2UiFunctionCall(name, null, args), in ctx);

    private static A2UiNamedArg Arg(string name, A2UiDynamicValue val) => new(name, val);
    private static A2UiDynamicValue Lit(string s) => A2UiDynamicValue.FromLiteral(A2UiValue.FromString(s));
    private static A2UiDynamicValue Num(double d) => A2UiDynamicValue.FromLiteral(A2UiValue.FromNumber(d));
    private static A2UiDynamicValue Bool(bool b) => A2UiDynamicValue.FromLiteral(A2UiValue.FromBool(b));
    private static A2UiDynamicValue Path(string p) => A2UiDynamicValue.FromPath(p);

    private sealed class AgentOnlyTestFunction : IA2UiFunction
    {
        public A2UiFunctionMetadata Metadata { get; } = new(
            "serverSecret",
            A2UiConstants.BasicCatalogId,
            A2UiAllowedCallers.AgentOnly,
            RequiresUserActivation: false);

        public A2UiFunctionResult Invoke(A2UiNamedArg[] args, in A2UiEvalContext context) =>
            A2UiFunctionResult.FromValue(A2UiValue.True);
    }
}
