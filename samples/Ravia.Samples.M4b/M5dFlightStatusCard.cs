using System.Text;
using Ravia.A2Ui;
using Ravia.Controls;

namespace Ravia.Samples.M4b;

/// <summary>Source-generated custom A2UI v1.0 catalog for the M5d showcase.</summary>
[A2UiCatalog("urn:ravia:demo", Title = "Ravia M5d Demo Catalog", Description = "Custom NativeAOT components mixed into A2UI v1.0 surfaces.")]
public static partial class M5dDemoA2UiCatalog;

/// <summary>
/// Custom <c>[A2UiCatalogComponent]</c> widget demonstrating zero-reflection Roslyn binder generation,
/// mixed <c>@catalogId</c> rendering, and two-way <c>@path</c> bindings under NativeAOT.
/// </summary>
[A2UiCatalogComponent("urn:ravia:demo", "FlightStatusCard", Description = "Live flight boarding status card with alert opt-in.")]
public sealed partial class M5dFlightStatusCard : RaviaComponent
{
    private const uint AlertCallSiteId = 1u;
    private const uint AlertKey = 0x464C_414Cu; // 'FLAL'

    private string _cachedFlight = string.Empty;
    private byte[] _flightUtf8 = Array.Empty<byte>();
    private string _cachedGate = "TBD";
    private byte[] _gateUtf8 = "Gate TBD"u8.ToArray();

    /// <summary>Flight designator (e.g., <c>LH454</c>).</summary>
    [Parameter]
    [A2UiProp(Required = true, Description = "Flight designator code.")]
    public string FlightCode { get; set; } = string.Empty;

    /// <summary>Boarding gate identifier.</summary>
    [Parameter]
    [A2UiProp(Description = "Assigned departure gate.")]
    public string Gate { get; set; } = "TBD";

    /// <summary>Two-way toggle for gate-change notifications.</summary>
    [Parameter]
    [A2UiProp(TwoWay = true, Description = "Whether gate-change alerts are enabled.")]
    public bool AlertsEnabled { get; set; }

    /// <summary>Two-way callback wired automatically by <c>Ravia.A2Ui.Generators</c>.</summary>
    [Parameter]
    public RaviaCallback<bool> AlertsEnabledChanged { get; set; }

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        if (!string.Equals(_cachedFlight, FlightCode, StringComparison.Ordinal))
        {
            _cachedFlight = FlightCode;
            _flightUtf8 = Encoding.UTF8.GetBytes("Flight " + FlightCode);
        }

        if (!string.Equals(_cachedGate, Gate, StringComparison.Ordinal))
        {
            _cachedGate = Gate;
            _gateUtf8 = Encoding.UTF8.GetBytes("Gate " + Gate);
        }

        Style cardStyle = Style.Default with
        {
            Direction = FlexDirection.Row,
            AlignItems = AlignItems.Center,
            JustifyContent = JustifyContent.SpaceBetween,
            Padding = new Edges(12f, 14f, 12f, 14f),
            BorderRadius = Corners.All(10f),
            BorderWidth = 1f,
            BorderColor = ColorToken.FromTheme(ThemeColorId.Accent),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            GapColumn = 12f,
        };
        _ = b.OpenRow(in cardStyle);

        Style infoCol = Style.Default with { Direction = FlexDirection.Column, GapRow = 2f };
        _ = b.OpenCol(in infoCol);
        Style codeStyle = Style.Default with { FontSize = 15f, FontWeight = 700, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in codeStyle, _flightUtf8);
        Style gateStyle = Style.Default with { FontSize = 12f, TextColor = ColorToken.FromTheme(ThemeColorId.TextSecondary) };
        _ = b.Text(in gateStyle, _gateUtf8);
        b.CloseCol();

        if (!b.TryGetChild(selfId, AlertCallSiteId, AlertKey, out Checkbox? chk, out ComponentId chkId))
        {
            chk = new Checkbox();
            chkId = b.MountChild(selfId, AlertCallSiteId, AlertKey, chk);
        }

        bool changed = chk.Value != AlertsEnabled ||
                       !string.Equals(chk.Label, "Gate Alerts", StringComparison.Ordinal) ||
                       !chk.ValueChanged.Equals(AlertsEnabledChanged);
        if (changed)
        {
            chk.Value = AlertsEnabled;
            chk.Label = "Gate Alerts";
            chk.TestId = "flight_alerts_chk";
            chk.ValueChanged = AlertsEnabledChanged;
        }

        b.RenderChild(chk, chkId, paramsChanged: changed);
        b.CloseRow();
    }

    /// <summary>
    /// Deterministic NativeAOT self-check executed during <c>--smoke-check</c>, exercising
    /// <see cref="A2UiSession"/>, source-generated <see cref="M5dDemoA2UiCatalog"/>,
    /// <c>InvariantGlobalization=true</c> formatting, two-way mutations, and static JSON Schema generation.
    /// </summary>
    public static void RunAotSelfCheck()
    {
        A2UiCatalogRegistry catalog = new A2UiCatalogBuilder()
            .AddBasicCatalog()
            .AddCatalog(M5dDemoA2UiCatalog.Instance)
            .Build();

        var session = new A2UiSession(catalog);
        bool ok = session.IngestMessage("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "aot_smoke",
            "catalogId": "https://a2ui.org/specification/v1_0/catalogs/basic/catalog.json",
            "sendDataModel": true,
            "dataModel": {
              "fare": 450.5,
              "depart": "2026-12-07T14:30:00Z",
              "flight": { "code": "LH454", "gate": "B12", "alerts": true }
            },
            "components": [
              { "id": "root", "component": "Column", "children": ["fare_txt", "date_txt", "flight_card"] },
              { "id": "fare_txt", "component": "Text", "text": { "@call": "formatCurrency", "args": { "value": { "@path": "/fare" }, "currency": "EUR" } } },
              { "id": "date_txt", "component": "Text", "text": { "@call": "formatDate", "args": { "value": { "@path": "/depart" }, "format": "medium" } } },
              { "id": "flight_card", "@catalogId": "urn:ravia:demo", "component": "FlightStatusCard", "flightCode": { "@path": "/flight/code" }, "gate": { "@path": "/flight/gate" }, "alertsEnabled": { "@path": "/flight/alerts" } }
            ]
          }
        }
        """u8, out A2UiProtocolError err);

        if (!ok || !session.TryGetSurface("aot_smoke", out A2UiSurfaceState? state) || state is null)
        {
            throw new InvalidOperationException($"M5d A2UI NativeAOT self-check failed: {err.Code} {err.Message}");
        }

        // Evaluate formatCurrency and formatDate under <InvariantGlobalization>true</InvariantGlobalization>.
        var evalCtx = new A2UiEvalContext(
            state.DataModel,
            catalog.Functions,
            state.Limits,
            A2UiSurfaceOptions.Default,
            scopePrefix: null,
            A2UiInvocationOrigin.PassiveExpression,
            callDepth: 0);

        var curCall = new A2UiFunctionCall(
            "formatCurrency",
            null,
            [
                new A2UiNamedArg("value", A2UiDynamicValue.FromPath("/fare")),
                new A2UiNamedArg("currency", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("EUR"))),
            ]);
        A2UiFunctionResult curRes = A2UiExpressionEvaluator.EvaluateCall(curCall, in evalCtx);
        if (curRes.HasError || !string.Equals(curRes.Value.StringValue, "€450.50", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M5d A2UI NativeAOT formatCurrency failed: '{curRes.Value.StringValue}'.");
        }

        var dateCall = new A2UiFunctionCall(
            "formatDate",
            null,
            [
                new A2UiNamedArg("value", A2UiDynamicValue.FromPath("/depart")),
                new A2UiNamedArg("format", A2UiDynamicValue.FromLiteral(A2UiValue.FromString("medium"))),
            ]);
        A2UiFunctionResult dateRes = A2UiExpressionEvaluator.EvaluateCall(dateCall, in evalCtx);
        if (dateRes.HasError || !string.Equals(dateRes.Value.StringValue, "Dec 7, 2026", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"M5d A2UI NativeAOT formatDate failed: '{dateRes.Value.StringValue}'.");
        }

        // Exercise 2-way @path mutation & read-back inside the NativeAOT binary.
        if (!state.DataModel.TrySetScalar("/flight/alerts", A2UiValue.False, out A2UiProtocolError mutErr) ||
            !state.DataModel.TryGetValue("/flight/alerts", out A2UiValue alertsVal, out _) ||
            alertsVal.BoolValue)
        {
            throw new InvalidOperationException($"M5d A2UI NativeAOT 2-way @path mutation failed: {mutErr.Code} {mutErr.Message}");
        }

        string schema = A2UiCatalogManifestWriter.WriteCatalogManifestJson(catalog, "urn:ravia:demo");
        if (!schema.Contains("FlightStatusCard", StringComparison.Ordinal) || !schema.Contains("flightCode", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("M5d A2UI NativeAOT catalog manifest missing expected FlightStatusCard schema.");
        }
    }
}
