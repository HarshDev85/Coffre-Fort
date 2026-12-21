// Lets the design time factory find the project folder, and from it "Server/appsettings.json", from this source file
[assembly: DesignTimeProject]

namespace Vault.Model.Context;

/// <summary>
/// The design time DbContext for EF Core Tools commands.
/// </summary>
public class DesignTimeDbContextFactory : DesignTimeApplicationDbContextFactory<ApplicationDbContext>
{
    /// <summary>
    /// Create a new database context for EF Core Tools commands.
    /// </summary>
    /// <param name="args">The event arguments containing the configuration and options builder.</param>
    /// <returns>The new database context.</returns>
    protected override ApplicationDbContext CreateDbContext(DesignTimeCreateDbContextEventArgs<ApplicationDbContext> args)
    {
        // Configure the database context with the loaded configuration
        ApplicationDbContext.Configure(args.Builder, args.Configuration, true);
        // Return the new database context
        return new ApplicationDbContext(args.Builder.Options);
    }

}
