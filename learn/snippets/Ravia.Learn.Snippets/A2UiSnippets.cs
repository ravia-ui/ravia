using System.Text;
using Ravia.A2Ui;
using Ravia.A2Ui.Video;

namespace Ravia.Learn.Snippets;

#region CustomCatalog
[A2UiCatalog("urn:acme:widgets", Title = "Acme Custom Widgets", Description = "NativeAOT source-generated custom widgets.")]
public static partial class AcmeA2UiCatalog;

[A2UiCatalogComponent("urn:acme:widgets", "FlightStatusCard", Description = "Live flight status badge")]
public sealed class FlightStatusCard : RaviaComponent
{
    [Parameter]
    [A2UiProp("flightNumber", Required = true)]
    public string FlightNumber { get; set; } = string.Empty;

    [Parameter]
    [A2UiProp("gate")]
    public string Gate { get; set; } = "TBD";

    public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
    {
        Style card = Style.Default with
        {
            Direction = FlexDirection.Row,
            GapColumn = 8f,
            Padding = new Edges(10f, 14f, 10f, 14f),
            BorderRadius = Corners.All(10f),
            Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
        };
        _ = b.OpenRow(in card);
        Style title = Style.Default with { FontSize = 15f, FontWeight = 600, TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
        _ = b.Text(in title, $"{FlightNumber} • Gate {Gate}");
        b.CloseRow();
    }
}
#endregion CustomCatalog

#region SessionSetup
public static class A2UiSnippetUsage
{
    public static A2UiSession CreateSession()
    {
        A2UiCatalogRegistry catalog = new A2UiCatalogBuilder()
            .AddBasicCatalog()
            .AddCatalog(AcmeA2UiCatalog.Instance)
            .Build();

        var urlPolicy = new A2UiUrlPolicy()
            .RegisterAssetPackage("Ravia.Learn.Snippets", typeof(A2UiSnippetUsage).Assembly);

        var options = new A2UiSurfaceOptions
        {
            UrlPolicy = urlPolicy,
            OpenUrlHandler = uri =>
            {
                Console.WriteLine($"Opening {uri}");
                return true;
            },
        }.UseRaviaVideo(autoPlay: false, showControls: true);

        var session = new A2UiSession(catalog: catalog, options: options);
        session.ClientMessageProduced += msg =>
        {
            // Forward serialized JSON to your A2A / SSE / WebSocket / AG-UI agent transport.
            string json = A2UiProtocolSerializer.SerializeToString(in msg);
            Console.WriteLine($"[{msg.Kind}] {json}");
        };

        // Feed A2UI v1.0 JSON envelopes from any transport (or stream JSONL via IngestJsonLinesAsync).
        byte[] message = Encoding.UTF8.GetBytes("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "main",
            "dataModel": { "flight": { "number": "RV-204", "gate": "B12" } },
            "components": [
              { "id": "root", "component": "Column", "children": ["hdr", "flight_card"] },
              { "id": "hdr", "component": "Text", "variant": "h2", "text": "**Live** Agent Surface" },
              {
                "id": "flight_card",
                "@catalogId": "urn:acme:widgets",
                "component": "FlightStatusCard",
                "flightNumber": { "@path": "/flight/number" },
                "gate": { "@path": "/flight/gate" }
              }
            ]
          }
        }
        """);
        session.IngestMessage(message);

        // Export the static NativeAOT JSON Schema catalog manifest to send in the A2UI handshake.
        string schemaJson = A2UiCatalogManifestWriter.WriteCatalogManifestJson(catalog, "urn:acme:widgets");
        _ = schemaJson;

        return session;
    }
}
#endregion SessionSetup
