using Ravia.Camera;
using Ravia.RichText;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked Learn documentation snippets for federated native plugins,
/// <c>Ravia.Camera</c>, and <c>Ravia.RichText</c> (<c>M6a.2</c>).
/// </summary>
public static class M6a2NativePluginsSnippets
{
    // #region m6a2-camera-registration
    public static RaviaAppBuilder ConfigureCameraAndRichText() =>
        RaviaAppBuilder.Create()
            .UseWindowTitle("Camera & RichText")
            .UseCamera()
            .UseRichText()
            .UseRoot(_ => new CameraScannerPage());
    // #endregion m6a2-camera-registration

    // #region m6a2-camera-view
    public sealed class CameraScannerPage : RaviaComponent
    {
        public string LastBarcode { get; private set; } = string.Empty;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId id = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenCol(in root, id.Value);
            if (!b.TryGetChild(id, 1u, 0u, out CameraView? camera, out ComponentId camId))
            {
                camera = new CameraView
                {
                    Facing = CameraFacing.Back,
                    PreviewMode = CameraPreviewMode.GpuViewport,
                    BarcodeFormats = BarcodeFormat.QrCode | BarcodeFormat.Ean13,
                    Active = true,
                    OnBarcodeDetected = new RaviaCallback<BarcodeDetection>(
                        this,
                        static (owner, detection) =>
                        {
                            var self = (CameraScannerPage)owner;
                            self.LastBarcode = detection.RawValue;
                            self.StateHasChanged();
                        }),
                };
                camId = b.MountChild(id, 1u, 0u, camera);
            }

            b.RenderChild(camera, camId, paramsChanged: false);
            b.CloseCol();
        }
    }
    // #endregion m6a2-camera-view

    // #region m6a2-richtext-document
    public static (string SafeHtml, string Markdown) FormatAndSanitizeRichDocument()
    {
        RichDocument doc = RichDocument.FromHtml(
            "<h1>Release Notes</h1><p><strong>Zero-GC</strong> GPU rendering with <script>alert(1)</script><a href=\"https://ravia-ui.github.io/ravia\">Ravia UI</a>.</p>");
        doc.ToggleMark(
            RichInlineMarks.Italic,
            new RichDocumentSelection(new RichDocumentPosition(1, 0), new RichDocumentPosition(1, 7)));
        return (doc.ToHtml(), doc.ToMarkdown());
    }
    // #endregion m6a2-richtext-document

    // #region m6a2-richtext-editor
    public sealed class RichNoteComposer : RaviaComponent
    {
        private readonly RichDocument _document = RichDocument.FromMarkdown("## Draft\nWrite **formatted** notes.");

        public int SubmitCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId id = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenCol(in root, id.Value);
            if (!b.TryGetChild(id, 1u, 0u, out RichTextEditor? editor, out ComponentId editorId))
            {
                editor = new RichTextEditor
                {
                    Document = _document,
                    ToolbarMode = RichTextToolbarMode.Standard,
                    Placeholder = "Type a note...",
                    SubmitOnEnter = true,
                    OnSubmit = new RaviaCallback(this, static owner => ((RichNoteComposer)owner).SubmitCount++),
                };
                editorId = b.MountChild(id, 1u, 0u, editor);
            }

            b.RenderChild(editor, editorId, paramsChanged: false);
            b.CloseCol();
        }
    }
    // #endregion m6a2-richtext-editor
}
