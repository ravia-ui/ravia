using Ravia.Controls;

namespace Ravia.Tools.Tests.Components;

public partial class M4d1DiagnosticsShowcase : IBackHandler
{
    public static int SecretGetterEvalCount { get; set; }

    private readonly SelectOption[] _roles =
    [
        new("admin", "Admin"),
        new("viewer", "Viewer"),
    ];

    private readonly int[] _rows = Enumerable.Range(0, 16).ToArray();
    private readonly string[] _rowIds = Enumerable.Range(0, 16).Select(static i => $"row-{i}").ToArray();
    private bool _notify;
    private string? _selectedRole = "admin";
    private string _apiToken = "tok_live_do_not_expose_12345";

    [Parameter]
    public string Title { get; set; } = "Diagnostics Showcase";

    public int SaveCount { get; private set; }

    public int ContextMenuCount { get; private set; }

    public int BackCount { get; private set; }

    public int TickCount { get; set; }

    public bool AsyncCompleted { get; private set; }

    public bool ThrowOnSave { get; set; }

    public bool ThrowInAsync { get; set; }

    public bool ShowMemoBadge { get; set; } = true;

    public string BadgeLabel { get; set; } = "Memoized";

    public string NameValue { get; set; } = "Ada";

    public string BioValue { get; set; } = "Notes";

    public bool NotifyEnabled => _notify;

    public string? SelectedRole => _selectedRole;

    public string BrokenComputed => throw new InvalidOperationException("Simulated getter failure");

    public string SecretPassword
    {
        get
        {
            SecretGetterEvalCount++;
            return "super_secret_password_999";
        }
    }

    public bool CanHandleBack => true;

    protected override void OnInitialized()
    {
        RegisterBackHandler(this);
        _ = _apiToken;
    }

    public override void OnUnmount()
    {
        UnregisterBackHandler(this);
    }

    public bool HandleBack()
    {
        BackCount++;
        StateHasChanged();
        return true;
    }

    public void NotifyExternalChange() => StateHasChanged();

    private void HandleSaveClick()
    {
        if (ThrowOnSave)
        {
            throw new InvalidOperationException("Boom from sync save");
        }

        SaveCount++;
        StateHasChanged();
    }

    private void HandleContextMenu()
    {
        ContextMenuCount++;
        StateHasChanged();
    }

    private void HandleAsyncClick()
    {
        RunAsync(async () =>
        {
            await Task.Yield();
            if (ThrowInAsync)
            {
                throw new InvalidOperationException("Boom from async workflow");
            }

            AsyncCompleted = true;
            StateHasChanged();
        });
    }

    private void HandleNameInput(in UiEvent e)
    {
        NameValue = GetInputText(in e);
        StateHasChanged();
    }

    private void HandleBioInput(in UiEvent e)
    {
        BioValue = GetInputText(in e);
        StateHasChanged();
    }
}
