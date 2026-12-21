using System.Globalization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Vault.Core;
using Vault.Web;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

var configuredIterations = int.TryParse(
	builder.Configuration["VaultEncryption:Iterations"],
	NumberStyles.None,
	CultureInfo.InvariantCulture,
	out var parsedIterations)
	? parsedIterations
	: VaultEncryptionDefaults.DefaultIterations;

builder.Services.AddScoped<IndexedDbVaultStorage>();
builder.Services.AddScoped<IVaultStorage>(services => services.GetRequiredService<IndexedDbVaultStorage>());
builder.Services.AddScoped<ICryptoService, WebCryptoService>();
builder.Services.AddSingleton(new VaultEncryptionOptions { Iterations = configuredIterations });
builder.Services.AddScoped<VaultService>();

await builder.Build().RunAsync();