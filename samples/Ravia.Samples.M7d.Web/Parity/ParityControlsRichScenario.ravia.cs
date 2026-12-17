using System.Text;
using Ravia.A2Ui;
using Ravia.Controls;
using Ravia.RichText;

namespace Ravia.Samples.M7d.Web.Parity;

/// <summary>Scenario 6 (<c>controls-rich</c>): <c>TabBar</c>, <c>Switch</c>, <c>Checkbox</c>, <c>Slider</c>, <c>DataGrid</c>, <c>RichTextEditor</c>, and <c>A2UiSurface</c>.</summary>
public sealed partial class ParityControlsRichScenario : IParityScenarioComponent
{
    private static readonly TabItem[] s_tabs =
    [
        new("tab-0", "General"),
        new("tab-1", "Display"),
        new("tab-2", "Export"),
    ];

    private static readonly float[] s_gridColumnWidths = [160f, 140f, 120f];
    private static readonly string[] s_gridHeaders = ["Control", "Renderer", "GC"];
    private static readonly string[] s_gridCells =
    [
        "TabBar", "HTML+GPU", "0 B",
        "DataGrid", "HTML+GPU", "0 B",
        "RichText", "HTML+GPU", "0 B",
    ];

    private static readonly byte[] s_a2uiPayload = Encoding.UTF8.GetBytes("""
    {
      "version": "1.0",
      "createSurface": {
        "surfaceId": "parity_a2ui",
        "dataModel": { "status": "ready" },
        "components": [
          { "id": "root", "component": "Row", "children": ["lbl", "btn"] },
          { "id": "lbl", "component": "Text", "text": "A2UI Parity Surface" },
          { "id": "btn_txt", "component": "Text", "text": "Ping Agent" },
          { "id": "btn", "component": "Button", "child": "btn_txt", "action": { "name": "parity_ping" } }
        ]
      }
    }
    """);

    private static readonly A2UiCatalogRegistry s_catalog = new A2UiCatalogBuilder()
        .AddBasicCatalog()
        .Build();

    private readonly TabItem[] _tabs = s_tabs;
    private readonly RaviaCallback<int> _onTabChanged;
    private readonly RaviaCallback _onDocChanged;
    private readonly RaviaCallback<A2UiClientMessage> _onClientMessage;
    private readonly RichDocument _document;
    private readonly A2UiSession _a2uiSession;

    private int _selectedTab;
    private bool _switchOn = true;
    private bool _checked;
    private double _sliderValue = 40.0;
    private int _docEdits;
    private int _a2uiActions;

    /// <summary>Creates a new <see cref="ParityControlsRichScenario"/>.</summary>
    public ParityControlsRichScenario()
    {
        _onTabChanged = new RaviaCallback<int>(this, static (owner, index) => ((ParityControlsRichScenario)owner).OnTabChanged(index));
        _onDocChanged = new RaviaCallback(this, static owner => ((ParityControlsRichScenario)owner).OnDocChanged());
        _onClientMessage = new RaviaCallback<A2UiClientMessage>(
            this,
            static (owner, msg) => ((ParityControlsRichScenario)owner).OnA2UiClientMessage(msg));
        _document = RichDocumentHtmlCodec.FromHtml("<p>Hello <strong>Parity</strong></p>");
        _a2uiSession = new A2UiSession(catalog: s_catalog);
        _ = _a2uiSession.IngestMessage(s_a2uiPayload);
    }

    private void OnTabChanged(int index)
    {
        if (_selectedTab == index)
        {
            return;
        }

        _selectedTab = index;
        StateHasChanged();
    }

    private void OnDocChanged()
    {
        _docEdits++;
        StateHasChanged();
    }

    private void OnA2UiClientMessage(A2UiClientMessage _)
    {
        _a2uiActions++;
        StateHasChanged();
    }

    /// <inheritdoc />
    public string GetParityStateSummary() =>
        $"tab={_selectedTab};switch={(_switchOn ? 1 : 0)};check={(_checked ? 1 : 0)};slider={(int)_sliderValue};docEdits={_docEdits};a2ui={_a2uiActions}";
}
