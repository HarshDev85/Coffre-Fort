namespace Vault.Client.Shared;

/// <summary>
/// Optional page layout (title above the page content).
/// </summary>
public partial class PageLayout : LgLayoutComponentBase
{

    ///<inheritdoc/>
    protected override Task OnPageLoadAsync()
    {
        return Task.CompletedTask;
    }

}
