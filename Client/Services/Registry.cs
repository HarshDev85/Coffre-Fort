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
        services.AddScoped<WebDavVaultRemote>();
        services.AddScoped<IVaultRemote>(provider => provider.GetRequiredService<WebDavVaultRemote>());
        services.AddScoped<VaultSynchronizer>();
        services.AddScoped<IShareCrypto, WebShareCrypto>();
        services.AddScoped<VaultSharing>();
        services.AddScoped<IVaultSyncSettingsStorage>(provider => provider.GetRequiredService<IndexedDbVaultStorage>());
        services.AddScoped<VaultSyncManager>();
        services.AddSingleton(new VaultAutoLockOptions
        {
            Inactivity = TimeSpan.FromMinutes(GetDelay(configuration["VaultAutoLock:InactivityMinutes"], VaultAutoLockOptions.DefaultInactivityMinutes)),
            Hidden = TimeSpan.FromSeconds(GetDelay(configuration["VaultAutoLock:HiddenSeconds"], VaultAutoLockOptions.DefaultHiddenSeconds))
        });
        services.AddSingleton(new VaultClipboardOptions
        {
            ClearDelay = TimeSpan.FromSeconds(GetDelay(configuration["VaultClipboard:ClearSeconds"], VaultClipboardOptions.DefaultClearSeconds))
        });
        services.AddScoped<VaultClipboard>();
        services.AddSingleton(new PasswordGeneratorOptions
        {
            Length = int.TryParse(configuration["VaultPasswordGenerator:Length"], out var length) ? length : PasswordGeneratorOptions.DefaultLength,
            Lowercase = GetSwitch(configuration["VaultPasswordGenerator:Lowercase"]),
            Uppercase = GetSwitch(configuration["VaultPasswordGenerator:Uppercase"]),
            Digits = GetSwitch(configuration["VaultPasswordGenerator:Digits"]),
            Symbols = configuration["VaultPasswordGenerator:Symbols"] ?? PasswordGeneratorOptions.DefaultSymbols,
            AvoidSimilarCharacters = GetSwitch(configuration["VaultPasswordGenerator:AvoidSimilarCharacters"])
        });
        services.AddSingleton<PasswordGenerator>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(new VaultBiometricsOptions
        {
            PassphraseInterval = TimeSpan.FromDays(GetDelay(configuration["VaultBiometrics:PassphraseDays"], VaultBiometricsOptions.DefaultPassphraseDays))
        });
        services.AddScoped<IBiometricStorage>(provider => provider.GetRequiredService<IndexedDbVaultStorage>());
        services.AddScoped<IBiometricCrypto, WebBiometricCrypto>();
        services.AddScoped<VaultBiometrics>();
        services.AddScoped<VaultAutoLock>();
        services.AddScoped<VaultActivityMonitor>();
    }

    /// <summary>
    /// Read a delay of the settings; a missing or invalid value must not disable the protection (only zero does).
    /// </summary>
    /// <param name="value">The value of the settings.</param>
    /// <param name="defaultValue">The value used when it is missing or invalid.</param>
    /// <returns>The delay.</returns>
    private static int GetDelay(string? value, int defaultValue)
    {
        return int.TryParse(value, out var delay) && delay >= 0 ? delay : defaultValue;
    }

    /// <summary>
    /// Read a rule of the settings that is on by default; only <c>false</c> turns it off.
    /// </summary>
    /// <param name="value">The value of the settings.</param>
    /// <returns><c>true</c> when the rule applies.</returns>
    private static bool GetSwitch(string? value)
    {
        return !bool.TryParse(value, out var isOn) || isOn;
    }

}
