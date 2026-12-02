using LostSales.Web.Services;
using Microsoft.AspNetCore.Components;

namespace LostSales.Web.Components;

/// <summary>
/// Base for pages that load from the API under the selected user and reload when the user switches.
/// While reloading, the previous render stays on screen at reduced opacity (no skeleton, no layout jump).
/// </summary>
public abstract class DashboardPage : ComponentBase, IDisposable
{
    [Inject] protected ApiClient Api { get; set; } = default!;
    [Inject] protected UserSession Session { get; set; } = default!;

    protected bool Loading { get; private set; }
    protected string? Error { get; private set; }
    protected bool Loaded { get; private set; }

    protected abstract Task LoadAsync();

    protected override async Task OnInitializedAsync()
    {
        Session.Changed += OnUserChanged;
        await ReloadAsync();
    }

    protected async Task ReloadAsync()
    {
        Loading = true;
        Error = null;
        StateHasChanged();
        try
        {
            await LoadAsync();
            Loaded = true;
        }
        catch (HttpRequestException ex)
        {
            Error = $"API'ye ulaşılamadı ({ex.Message}). API'nin http://localhost:5080 adresinde çalıştığından emin olun.";
        }
        finally
        {
            Loading = false;
            StateHasChanged();
        }
    }

    private void OnUserChanged() => InvokeAsync(ReloadAsync);
    public virtual void Dispose() => Session.Changed -= OnUserChanged;
}
