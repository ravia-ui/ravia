using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using Ravia.A2Ui;
using Ravia.RichText;

namespace Ravia.Samples.M7d.Web.Showcases;

/// <summary>
/// Unified Wave 5C (<c>C5b</c> / <c>M12c.2</c>) interactive showcase combining <see cref="RichTextEditor"/>,
/// streaming <see cref="A2UiSurface"/> (Basic Catalog + reflection-free custom <c>@catalogId</c> component),
/// and a compact <c>DataGrid</c> running identically on <c>Ravia.Web</c> (HTML) and <c>Ravia.WebGpu</c>.
/// </summary>
public sealed partial class WebRichTextA2UiShowcase
{
    /// <summary>Custom catalog URN registered for the showcase's <c>StatusMeter</c> component.</summary>
    public const string ShowcaseCatalogId = "urn:ravia:showcase";

    /// <summary>A2UI surface identifier rendered by this showcase.</summary>
    public const string DemoSurfaceId = "c5b_demo";

    private static readonly float[] s_gridColumnWidths = [180f, 120f, 160f];

    private static readonly string[] s_gridHeaders =
    [
        "Subsystem",
        "Backend Parity",
        "Steady-State GC",
    ];

    private static readonly string[] s_gridCells =
    [
        "RichTextEditor", "HTML + WebGPU", "0 B",
        "A2UiSurface (18)", "HTML + WebGPU", "0 B",
        "Custom @catalogId", "HTML + WebGPU", "0 B",
        "DataGrid", "HTML + WebGPU", "0 B",
    ];

    private static readonly byte[] s_initialSurfacePayload = Encoding.UTF8.GetBytes("""
    {
      "version": "1.0",
      "createSurface": {
        "surfaceId": "c5b_demo",
        "dataModel": {
          "release": {
            "name": "Ravia Web 1.0",
            "ready": true,
            "confidence": 80,
            "channel": "webgpu",
            "score": 70
          }
        },
        "components": [
          { "id": "root", "component": "Column", "children": ["hdr", "status_md", "tabs", "meter", "actions_row"] },
          { "id": "hdr", "component": "Text", "variant": "h2", "text": "Agent Release Planner" },
          { "id": "status_md", "component": "Text", "text": "Streaming **A2UI v1.0** with `0 B` steady-state GC." },
          {
            "id": "tabs",
            "component": "Tabs",
            "tabs": [
              { "title": "Configuration", "child": "tab_cfg" },
              { "title": "Review", "child": "tab_rev" }
            ]
          },
          { "id": "tab_cfg", "component": "Column", "children": ["tf_name", "cb_ready", "sl_conf", "cp_channel"] },
          { "id": "tab_rev", "component": "Card", "child": "rev_text" },
          { "id": "rev_text", "component": "Text", "text": { "@call": "formatString", "args": { "value": "Target: ${/release/name} (${/release/channel})" } } },
          {
            "id": "tf_name",
            "component": "TextField",
            "label": "Release Name",
            "placeholder": "Enter release name",
            "variant": "shortText",
            "value": { "@path": "/release/name" },
            "@checks": [{ "condition": { "@call": "required", "args": { "value": { "@path": "/release/name" } } }, "message": "Release name is required" }]
          },
          { "id": "cb_ready", "component": "CheckBox", "label": "Ready to ship", "value": { "@path": "/release/ready" } },
          { "id": "sl_conf", "component": "Slider", "label": "Confidence", "min": 0, "max": 100, "steps": 20, "value": { "@path": "/release/confidence" } },
          {
            "id": "cp_channel",
            "component": "ChoicePicker",
            "label": "Preferred Target",
            "displayStyle": "chips",
            "value": { "@path": "/release/channel" },
            "options": [
              { "label": "Semantic HTML", "value": "html" },
              { "label": "WebGPU", "value": "webgpu" }
            ]
          },
          {
            "id": "meter",
            "@catalogId": "urn:ravia:showcase",
            "component": "StatusMeter",
            "title": "Readiness Score",
            "score": { "@path": "/release/score" }
          },
          { "id": "actions_row", "component": "Row", "children": ["confirm_modal", "btn_publish"] },
          { "id": "confirm_modal", "component": "Modal", "title": "Confirm Deployment", "trigger": "btn_open_modal", "content": "modal_body" },
          { "id": "btn_open_modal", "component": "Button", "child": "btn_open_modal_lbl" },
          { "id": "btn_open_modal_lbl", "component": "Text", "text": "Inspect Summary" },
          { "id": "modal_body", "component": "Text", "text": "All desktop, mobile, HTML, and WebGPU invariants verified." },
          {
            "id": "btn_publish",
            "component": "Button",
            "variant": "primary",
            "child": "btn_publish_lbl",
            "action": {
              "event": {
                "name": "publish_release",
                "context": {
                  "release": { "@path": "/release/name" },
                  "channel": { "@path": "/release/channel" },
                  "score": { "@path": "/release/score" }
                }
              }
            }
          },
          { "id": "btn_publish_lbl", "component": "Text", "text": "Publish Release" }
        ]
      }
    }
    """);

    private static readonly A2UiCatalogRegistry s_catalog = new A2UiCatalogBuilder()
        .AddBasicCatalog()
        .AddComponent(ShowcaseStatusMeterBinder.Instance)
        .Build();

    private readonly RichDocument _document;
    private readonly A2UiSession _a2uiSession;
    private readonly RaviaCallback _onDocumentChanged;
    private readonly RaviaCallback<A2UiClientMessage> _onClientMessage;

    private bool _isReadOnly;
    private int _docChangeCount;
    private int _streamStep;
    private string _exportPreview = "Ready — click Export HTML or Export Markdown.";
    private string _lastActionLog = "No outgoing A2UI userAction yet.";

    /// <summary>Creates a new <see cref="WebRichTextA2UiShowcase"/>.</summary>
    public WebRichTextA2UiShowcase()
    {
        _document = CreateInitialDocument();
        _a2uiSession = new A2UiSession(catalog: s_catalog);
        _ = _a2uiSession.IngestMessage(s_initialSurfacePayload);

        _onDocumentChanged = new RaviaCallback(this, static owner => ((WebRichTextA2UiShowcase)owner).HandleDocumentChanged());
        _onClientMessage = new RaviaCallback<A2UiClientMessage>(
            this,
            static (owner, msg) => ((WebRichTextA2UiShowcase)owner).HandleClientMessage(msg));
    }

    /// <summary>Bound rich-text document edited by this showcase.</summary>
    public RichDocument Document => _document;

    /// <summary>Active A2UI v1.0 session backing the showcase's <see cref="A2UiSurface"/>.</summary>
    public A2UiSession A2UiSession => _a2uiSession;

    /// <summary>True when the showcase's <see cref="RichTextEditor"/> is currently read-only.</summary>
    public bool IsReadOnly => _isReadOnly;

    /// <summary>Latest exported HTML or Markdown preview text.</summary>
    public string ExportPreview => _exportPreview;

    /// <summary>Latest outgoing <see cref="A2UiClientMessage"/> summary logged by the showcase.</summary>
    public string LastActionLog => _lastActionLog;

    /// <summary>Cumulative count of rich-document mutation callbacks observed.</summary>
    public int DocumentChangeCount => _docChangeCount;

    /// <summary>Toggles <see cref="RichTextEditor.ReadOnly"/> mode.</summary>
    public void ToggleReadOnly()
    {
        _isReadOnly = !_isReadOnly;
        StateHasChanged();
    }

    /// <summary>Exports the current <see cref="Document"/> as sanitized HTML into <see cref="ExportPreview"/>.</summary>
    public void ExportHtml()
    {
        _exportPreview = RichDocumentHtmlCodec.ToHtml(_document);
        StateHasChanged();
    }

    /// <summary>Exports the current <see cref="Document"/> as Markdown into <see cref="ExportPreview"/>.</summary>
    public void ExportMarkdown()
    {
        _exportPreview = RichDocumentMarkdownCodec.ToMarkdown(_document);
        StateHasChanged();
    }

    /// <summary>Streams a live A2UI v1.0 <c>updateDataModel</c> message into <see cref="A2UiSession"/>.</summary>
    public void StreamDataUpdate()
    {
        _streamStep++;
        int nextScore = 70 + ((_streamStep % 4) * 10);
        string json = $"{{\"version\":\"1.0\",\"updateDataModel\":{{\"surfaceId\":\"c5b_demo\",\"path\":\"/release/score\",\"value\":{nextScore}}}}}";
        _ = _a2uiSession.IngestMessage(Encoding.UTF8.GetBytes(json));
        StateHasChanged();
    }

    private void HandleDocumentChanged()
    {
        _docChangeCount++;
        StateHasChanged();
    }

    private void HandleClientMessage(A2UiClientMessage msg)
    {
        _lastActionLog = msg.Kind == A2UiClientMessageKind.Action
            ? $"userAction: {msg.Name} (source: {msg.SourceComponentId})"
            : $"error: {msg.Error.Code} ({msg.Error.Message})";
        StateHasChanged();
    }

    private static RichDocument CreateInitialDocument()
    {
        const string initialHtml =
            "<h1>Ravia Web Release Notes</h1>" +
            "<p>Built with <strong>bold</strong>, <em>italic</em>, <code>0 B GC</code>, and <a href=\"https://ravia.dev\">Ravia UI</a>.</p>" +
            "<ul><li>Semantic HTML + ARIA v2 projection</li></ul>" +
            "<ol><li>Direct WebGPU single-pass rendering</li></ol>" +
            "<blockquote>Write once in portable .ravia across Desktop, Mobile, HTML, and WebGPU.</blockquote>";
        return RichDocumentHtmlCodec.FromHtml(initialHtml);
    }

    private sealed class StatusMeterProps : IA2UiParsedProps
    {
        public A2UiDynamicValue Title;
        public A2UiDynamicValue Score;
    }

    private sealed class StatusMeterWidget : RaviaComponent
    {
        private const uint RootKey = 0x534D_5254u;
        private const uint BumpBtnKey = 0x534D_4254u;
        private const ushort BumpSlotId = 1;

        private string _cachedTitle = string.Empty;
        private byte[] _cachedTitleUtf8 = [];

        public string Title { get; set; } = "Readiness Score";
        public double Score { get; set; }
        public RaviaCallback<double> ScoreChanged { get; set; }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == BumpSlotId && e.Kind == UiEventKind.Click)
            {
                double next = Score >= 100d ? 10d : Math.Min(100d, Score + 10d);
                ScoreChanged.Invoke(next);
            }
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!string.Equals(_cachedTitle, Title, StringComparison.Ordinal))
            {
                _cachedTitle = Title;
                _cachedTitleUtf8 = string.IsNullOrEmpty(Title) ? [] : Encoding.UTF8.GetBytes(Title);
            }

            Style rowStyle = Ravia.Style.Default with
            {
                Direction = FlexDirection.Row,
                AlignItems = AlignItems.Center,
                JustifyContent = JustifyContent.SpaceBetween,
                GapColumn = 10f,
                Padding = new Edges(8f, 12f, 8f, 12f),
                BorderRadius = Corners.All(8f),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
            };
            uint rootIdx = b.OpenRow(in rowStyle, selfId.Value, RootKey);
            b.SetAccessibilityRole(rootIdx, selfId.Value, RootKey, AccessibilityRole.ProgressBar);
            b.SetAccessibilityLabel(rootIdx, selfId.Value, RootKey, string.IsNullOrEmpty(Title) ? "Status meter" : Title);
            b.SetTestId(rootIdx, selfId.Value, RootKey, "c5b-status-meter");

            Style labelStyle = Ravia.Style.Default with
            {
                FontSize = 13f,
                FontWeight = 600,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.Text(in labelStyle, _cachedTitleUtf8.Length > 0 ? _cachedTitleUtf8 : "Status"u8);

            // Format numeric score directly into stackalloc UTF-8 (0 B GC, no double.ToString).
            Span<byte> scoreBuf = stackalloc byte[32];
            int scoreVal = double.IsFinite(Score) ? (int)Math.Clamp(Math.Round(Score), 0d, 100d) : 0;
            int written = 0;
            if (Utf8Formatter.TryFormat(scoreVal, scoreBuf, out int numLen))
            {
                written = numLen;
                scoreBuf[written++] = (byte)'%';
            }

            Style valueStyle = Ravia.Style.Default with
            {
                FontSize = 13f,
                FontWeight = 700,
                TextColor = ColorToken.FromTheme(ThemeColorId.Accent),
            };
            _ = b.Text(in valueStyle, scoreBuf[..written]);

            Style btnStyle = FrameBuilder.ButtonDefaultStyle with
            {
                MinHeight = Dimension.Px(32f),
                Padding = new Edges(4f, 10f, 4f, 10f),
                BorderRadius = Corners.All(6f),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.Accent),
                Background = ColorToken.FromTheme(ThemeColorId.AccentMuted),
            };
            uint btnIdx = b.OpenButton(
                in btnStyle,
                selfId.Value,
                BumpBtnKey,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                BumpSlotId);
            b.SetAccessibilityLabel(btnIdx, selfId.Value, BumpBtnKey, "Increase readiness score");
            b.SetTestId(btnIdx, selfId.Value, BumpBtnKey, "c5b-status-meter-bump");
            _ = b.Text(in labelStyle, "+10"u8);
            b.CloseButton();

            b.CloseRow();
        }
    }

    private sealed class ShowcaseStatusMeterBinder : IA2UiComponentBinder
    {
        private const uint WidgetCallSiteId = 0x534D_4353u;

        public static ShowcaseStatusMeterBinder Instance { get; } = new();

        public string CatalogId => ShowcaseCatalogId;

        public string ComponentType => "StatusMeter";

        public IA2UiParsedProps ParseProps(ref Utf8JsonReader reader, in A2UiParseContext context)
        {
            var props = new StatusMeterProps();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                if (reader.ValueTextEquals("title"u8))
                {
                    reader.Read();
                    props.Title = context.ReadDynamicValue(ref reader);
                }
                else if (reader.ValueTextEquals("score"u8))
                {
                    reader.Read();
                    props.Score = context.ReadDynamicValue(ref reader);
                }
                else
                {
                    reader.Read();
                    reader.Skip();
                }
            }

            return props;
        }

        public void Render(scoped ref FrameBuilder b, ref A2UiRenderContext context, IA2UiParsedProps rawProps)
        {
            var props = (StatusMeterProps)rawProps;
            double score = context.ResolveDouble(in props.Score, fallback: 0d);
            RaviaCallback<double> scoreCb = context.GetTwoWayDoubleCallback(0, in props.Score);

            if (!b.TryGetChild(context.OwnerId, WidgetCallSiteId, context.StableKey, out StatusMeterWidget? widget, out ComponentId childId))
            {
                widget = new StatusMeterWidget();
                childId = b.MountChild(context.OwnerId, WidgetCallSiteId, context.StableKey, widget);
            }

            string title = context.IsCacheDirty || string.IsNullOrEmpty(widget.Title)
                ? context.ResolveString(in props.Title, fallback: "Readiness Score")
                : widget.Title;

            bool changed = !string.Equals(widget.Title, title, StringComparison.Ordinal) ||
                           BitConverter.DoubleToInt64Bits(widget.Score) != BitConverter.DoubleToInt64Bits(score) ||
                           !widget.ScoreChanged.Equals(scoreCb);
            if (changed)
            {
                widget.Title = title;
                widget.Score = score;
                widget.ScoreChanged = scoreCb;
            }

            b.RenderChild(widget, childId, paramsChanged: changed);
        }

        public void WriteJsonSchema(Utf8JsonWriter writer)
        {
            writer.WriteStartObject();
            writer.WriteString("type", "object");
            writer.WritePropertyName("properties");
            writer.WriteStartObject();
            writer.WritePropertyName("title");
            writer.WriteStartObject();
            writer.WriteString("type", "string");
            writer.WriteEndObject();
            writer.WritePropertyName("score");
            writer.WriteStartObject();
            writer.WriteString("type", "number");
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
    }
}
