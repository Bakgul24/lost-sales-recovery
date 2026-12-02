using LostSales.Web.Services;
using Microsoft.AspNetCore.Components;

namespace LostSales.Web.Components;

/// <summary>
/// Base for pages that load from the API as the signed-in user (the API applies row-level security).
/// While reloading, the previous render stays on screen at reduced opacity (no skeleton, no layout jump).
/// </summary>
public abstract class DashboardPage : ComponentBase
{
    [Inject] protected ApiClient Api { get; set; } = default!;
    [Inject] private NavigationManager Nav { get; set; } = default!;

    protected bool Loading { get; private set; }
    protected string? Error { get; private set; }
    protected bool Loaded { get; private set; }

    protected abstract Task LoadAsync();

    protected override Task OnInitializedAsync() => ReloadAsync();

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
        catch (ApiUnauthorizedException)
        {
            // Token expired or the API restarted with a new key: clear the cookie and go to the sign-in page
            Nav.NavigateTo("account/expired", forceLoad: true);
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
}
