namespace Vault.Client.Services;

/// <summary>
/// Services defined in this application.
/// </summary>
public static class Registry
{

    /// <summary>
    /// Register services for dependency injection.
    /// </summary>
    /// <param name="services">The collection to register services.</param>
    /// <param name="configuration">The application settings (<c>wwwroot/appsettings.json</c>).</param>
    public static void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var configuredIterations = int.TryParse(configuration["VaultEncryption:Iterations"], out var iterations)
            ? iterations
            : VaultEncryptionDefaults.DefaultIterations;

        services.AddScoped<IndexedDbVaultStorage>();
        services.AddScoped<IVaultStorage>(provider => provider.GetRequiredService<IndexedDbVaultStorage>());
        services.AddScoped<ICryptoService, WebCryptoService>();
        services.AddSingleton(new VaultEncryptionOptions { Iterations = configuredIterations });
        services.AddScoped<VaultService>();
    }

}
