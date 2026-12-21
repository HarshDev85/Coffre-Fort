using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;

namespace Vault.Web;

/// <summary>
/// The web assembly application's configuration and event manager.
/// </summary>
public class Main : LgCustomApplication
{

    protected override void RegisterOpenIdConnectProvider(IServiceCollection services, Action<AuthorizationOptions> authConfigure)
    {
        services.AddAuthorizationCore(authConfigure);
        services.AddScoped<AuthenticationStateProvider, AnonymousAuthenticationStateProvider>();
        services.AddScoped<IAccessTokenProvider, AnonymousAccessTokenProvider>();
        services.AddScoped<BaseAddressAuthorizationMessageHandler>();
    }

    /// <summary>
    /// <summary>
    /// Register additional services for the application.
    /// </summary>
    /// <param name="builder">The WebApplicationBuilder.</param>
    protected override void OnInitialize(Microsoft.AspNetCore.Components.WebAssembly.Hosting.WebAssemblyHostBuilder builder)
    {
        // Set the target DOM element for root component
        builder.RootComponents.Add<Shared.App>("#app");
        // Register services defined in this application
        Services.Registry.RegisterServices(builder.Services, builder.Configuration);
    }

    protected override Task OnLoadRemoteConfigurationAsync(IConfigurationBuilder configuration, HttpClient httpClient)
    {
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Lagoon:RemotePublicUrl"] = httpClient.BaseAddress?.ToString()
        });
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public override string GetDefaultLanguage() => "fr";

}
