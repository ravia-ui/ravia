using Ravia.Bridge;

namespace Ravia.Learn.Snippets;

public partial class BridgeExamples
{
    private string _status = "Ready.";

    #region BridgeUsage
    protected override void OnInitialized()
    {
        Bridge.MenuBar.SetMenus([
            new MenuSection("File", [
                MenuItem.Action("file.open", "Open...", OpenDocument, new MenuKeyEquivalent("o")),
                MenuItem.Separator(),
                MenuItem.Action("file.share", "Share Status", ShareStatus),
            ]),
        ]);
    }

    private void OpenDocument() => RunAsync(async () =>
    {
        FileDialogResult result = await Bridge.FileDialog.OpenAsync(new OpenFileDialogOptions(
            Title: "Select a Document",
            Filters: [new FileFilter("Text", ["txt", "md"])]));
        _status = result.IsCancelled ? "Cancelled." : $"Opened {result.FirstPath}";
        StateHasChanged();
    });

    private void SaveToken() => RunAsync(async () =>
    {
        SecureStoreStatus status = await Bridge.SecureStore.SetAsync("dev.ravia.docs", "api-token", "demo-token");
        _status = $"SecureStore -> {status}";
        StateHasChanged();
    });

    private void ShareStatus() => RunAsync(async () =>
    {
        ShareResult result = await Bridge.Share.ShareAsync(new ShareRequest(Text: _status));
        _status = $"Share -> {result.Status}";
        StateHasChanged();
    });
    #endregion
}
