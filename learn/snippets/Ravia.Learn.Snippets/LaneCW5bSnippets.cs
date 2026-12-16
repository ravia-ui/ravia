using System.Text;
using Ravia.A2Ui;
using Ravia.A2Ui.Video;
using Ravia.RichText;
using Ravia.Web;
using Ravia.WebGpu;

namespace Ravia.Learn.Snippets;

/// <summary>
/// Compile-checked snippets for Wave 5C Slice C5b (<c>M12c.2</c>): portable <see cref="RichTextEditor"/>
/// and streaming <see cref="A2UiSurface"/> running identically on <see cref="RaviaWebHost"/> (HTML)
/// and <see cref="RaviaWebGpuHost"/> (WebGPU) with Accessibility v2 metadata and <c>0 B</c> steady-state GC.
/// </summary>
public static class LaneCW5bSnippets
{
    public static RichTextEditor CreateAccessibleRichTextEditor(RichDocument doc) =>
        new()
        {
            Document = doc,
            ToolbarMode = RichTextToolbarMode.Standard,
            Placeholder = "Write release notes...",
            AriaLabel = "Release notes editor",
            TestId = "release-notes-editor",
        };

    public static (string Html, string Markdown) ExportDocument(RichDocument doc) =>
        (RichDocumentHtmlCodec.ToHtml(doc), RichDocumentMarkdownCodec.ToMarkdown(doc));

    public static A2UiSession CreateStreamingSessionWithVideo(out A2UiSurface surface)
    {
        var options = new A2UiSurfaceOptions().UseRaviaVideo(autoPlay: false, showControls: true);
        var session = new A2UiSession(options: options);
        _ = session.IngestMessage(Encoding.UTF8.GetBytes("""
        {
          "version": "1.0",
          "createSurface": {
            "surfaceId": "agent_main",
            "dataModel": { "note": "Ship ready", "priority": "high" },
            "components": [
              { "id": "root", "component": "Column", "children": ["hdr", "tf", "cp"] },
              { "id": "hdr", "component": "Text", "variant": "h2", "text": "Agent Summary" },
              { "id": "tf", "component": "TextField", "label": "Note", "value": { "@path": "/note" } },
              {
                "id": "cp",
                "component": "ChoicePicker",
                "label": "Priority",
                "displayStyle": "chips",
                "value": { "@path": "/priority" },
                "options": [
                  { "label": "Normal", "value": "normal" },
                  { "label": "High", "value": "high" }
                ]
              }
            ]
          }
        }
        """));

        surface = new A2UiSurface
        {
            Session = session,
            SurfaceId = "agent_main",
            AriaLabel = "Agent workspace surface",
            TestId = "agent-main-surface",
        };
        return session;
    }

    public static void MountIdenticallyOnHtmlAndWebGpu<TRoot>()
        where TRoot : RaviaComponent, new()
    {
        using var domBackend = new InMemoryWebDomBackend();
        using var webHost = new RaviaWebHost(domBackend);
        webHost.MountRoot(new TRoot());
        _ = webHost.RenderFrame();

        using var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend);
        gpuHost.MountRoot(new TRoot());
        _ = gpuHost.RenderFrame();
    }
}
