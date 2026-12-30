using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.Logging;
using Vault.Client.Standalone;

namespace Vault.Client;

/// <summary>
/// The web assembly application's configuration and event manager.
/// </summary>
/// <remarks>
/// This application runs without the Lagoon server: the configuration request and the authentication,
/// normally served by the server, are answered in the browser (see the "Standalone" folder).
/// </remarks>
public class Main : LgCustomApplication
{

    /// <summary>
    /// The local storage key of the Lagoon error log (<c>LgClientLoggerManager</c>).
    /// </summary>
    private const string STORED_ERRORS_KEY = "ErrorsContainer";

    /// <summary>
    /// Configure the default behaviors of the application.
    /// </summary>
    /// <param name="app">Default behaviors of the application.</param>
    protected override void OnConfigureBehavior(ApplicationBehavior app)
    {
        app.DevelopedByLogoUri = new List<string> { "images/about-logo.png", LOGO_URI_DZ };
    }

    /// <summary>
    /// Answer in the browser the requests that the Lagoon client sends to its own server routes.
    /// </summary>
    /// <param name="builder">An HttpClient builder.</param>
    /// <param name="name">The name of the HttpClient.</param>
    protected override void OnConfigureHttpClient(IHttpClientBuilder builder, string name)
    {
        base.OnConfigureHttpClient(builder, name);
        builder.AddHttpMessageHandler(() => new LocalServerRoutesHandler());
    }

    /// <summary>
    /// Register a local user instead of the OIDC provider of the Lagoon server.
    /// </summary>
    /// <param name="services">The collection to register services.</param>
    /// <param name="authConfigure">An action delegate to configure the authorization options.</param>
    protected override void RegisterOpenIdConnectProvider(IServiceCollection services, Action<AuthorizationOptions> authConfigure)
    {
        // Registered first: the OIDC registration of the base method uses "TryAdd" and keeps them
        services.AddScoped<LocalAuthenticationStateProvider>();
        services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<LocalAuthenticationStateProvider>());
        services.AddScoped<IAccessTokenProvider>(sp => sp.GetRequiredService<LocalAuthenticationStateProvider>());
        // The base method registers the authorization services and the policies of the application
        base.RegisterOpenIdConnectProvider(services, authConfigure);
    }

    /// <summary>
    /// Disable the Lagoon error log: it sends every error to the server and, without server, keeps it unencrypted in the
    /// local storage. An unexpected error could contain data of the vault: it is only written to the browser console.
    /// </summary>
    /// <returns>No provider.</returns>
    protected override ILoggerProvider? GetDefaultLoggerProvider()
    {
        return null;
    }

    /// <summary>
    /// Limit what is written to the browser console.
    /// </summary>
    /// <param name="loggingBuilder">The logging builder.</param>
    protected override void OnConfigureLogging(ILoggingBuilder loggingBuilder)
    {
        base.OnConfigureLogging(loggingBuilder);
        // No trace of the address of each request
        loggingBuilder.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
    }

    /// <summary>
    /// Remove the errors stored in this browser by the previous versions of the application.
    /// </summary>
    /// <param name="host">The application host.</param>
    protected override void OnConfigureHost(WebAssemblyHost host)
    {
        base.OnConfigureHost(host);
        LocalStorage.RemoveItem(GetLocalStorageKey(STORED_ERRORS_KEY));
    }

    /// <summary>
    /// Register additional services for the application.
    /// </summary>
    /// <param name="builder">The WebAssemblyHostBuilder.</param>
    protected override void OnInitialize(WebAssemblyHostBuilder builder)
    {
        builder.RootComponents.Add<Shared.App>("#app");
        Services.Registry.RegisterServices(builder.Services, builder.Configuration);
    }

    /// <inheritdoc/>
    public override string GetDefaultLanguage()
    {
        return "fr";
    }

}
