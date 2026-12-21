#pragma warning disable IDE0060 // Remove unused parameter

namespace Vault.Model.Seeds;

/// <summary>
/// Seeds the reference data of the application (parameter tables, bootstrap accounts, ...) in every environment.
/// </summary>
public static class DataSeeder
{

    #region constants

    /// <summary>
    /// The configuration section of the default admin account: its identity in "appsettings.json"; its "Password"
    /// only in "appsettings.Development.json" ("${DEV_APP_PWD}": user secret), or given by the
    /// "Seed__Admin__Password" environment variable (or a vault entry) elsewhere.
    /// </summary>
    private const string ADMIN_SECTION_KEY = "Seed:Admin";

    #endregion

    #region methods

    /// <summary>
    /// Fill the reference data of the database.
    /// </summary>
    /// <param name="db">The database context of the application.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public static async Task SeedAsync(ApplicationDbContext db, UserManager<ApplicationUser> userManager, IConfiguration configuration, CancellationToken cancellationToken)
    {
        // Create the default admin account
        await CreateAdminUserAsync(userManager, configuration.GetSection(ADMIN_SECTION_KEY));
    }

    /// <summary>
    /// Create the default admin account.
    /// </summary>
    /// <param name="userManager">The user manager.</param>
    /// <param name="adminSection">The configuration section of the account (the account isn't created without password).</param>
    private static async Task CreateAdminUserAsync(UserManager<ApplicationUser> userManager, IConfigurationSection adminSection)
    {
        string password = adminSection["Password"];
        if (!string.IsNullOrEmpty(password) && !userManager.Users.Any())
        {
            ApplicationUser newAdmin = new() {
                Id = Guid.NewGuid(),
                UserName = adminSection["UserName"],
                EmailConfirmed = true,
                Email = adminSection["Email"],
                FirstName = adminSection["FirstName"],
                LastName = adminSection["LastName"]
            };
            IdentityResult result = await userManager.CreateAsync(newAdmin, password);
            if (!result.Succeeded)
            {
                // E.g. the password doesn't comply with the password policy
                throw new InvalidOperationException($"The default admin account cannot be created: {string.Join(" ", result.Errors.Select(e => e.Description))}");
            }
            await userManager.AddToRoleAsync(newAdmin, Roles.Admin);
        }
    }

    #endregion

}
