using Vault.Model.Seeds;

namespace Vault.Tests.Model;

/// <summary>
/// Tests of the <see cref="DataSeeder"/>, which fills the reference data of the application at startup.
/// </summary>
public class DataSeederTests
{

    #region methods

    /// <summary>
    /// Build the services needed by the seeder (identity stores on the test database).
    /// </summary>
    /// <param name="database">The test database.</param>
    /// <returns>The service provider, to dispose by the caller.</returns>
    private static ServiceProvider BuildServices(TestDatabase database)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddScoped(_ => database.CreateDbContext());
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<ApplicationDbContext>();
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Build the configuration read by the seeder: the "Seed:Admin" section of "appsettings.json", completed with
    /// the password given by "appsettings.Development.json".
    /// </summary>
    /// <param name="adminPassword">The password of the default admin account.</param>
    /// <returns>The configuration.</returns>
    private static IConfiguration BuildConfiguration(string adminPassword)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string>
            {
                ["Seed:Admin:UserName"] = "test-admin",
                ["Seed:Admin:Email"] = "test-admin@example.com",
                ["Seed:Admin:FirstName"] = "Test",
                ["Seed:Admin:LastName"] = "Admin",
                ["Seed:Admin:Password"] = adminPassword
            })
            .Build();
    }

    #endregion

    #region tests

    /// <summary>
    /// No default admin account without password ("DEV_APP_PWD" secret undefined).
    /// </summary>
    [Fact]
    public async Task SeedAsync_WithoutAdminPassword_DoesNotCreateAnyUserAsync()
    {
        using TestDatabase database = new();
        using ServiceProvider services = BuildServices(database);
        ApplicationDbContext db = services.GetRequiredService<ApplicationDbContext>();
        UserManager<ApplicationUser> userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

        await DataSeeder.SeedAsync(db, userManager, BuildConfiguration(""), TestContext.Current.CancellationToken);

        db.Users.Should().BeEmpty();
    }

    /// <summary>
    /// The default admin account is created from the "Seed:Admin" section, with the admin role, when its password
    /// is defined.
    /// </summary>
    [Fact]
    public async Task SeedAsync_WithAdminPassword_CreatesTheAdminAccountAsync()
    {
        using TestDatabase database = new();
        using ServiceProvider services = BuildServices(database);
        ApplicationDbContext db = services.GetRequiredService<ApplicationDbContext>();
        UserManager<ApplicationUser> userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

        await DataSeeder.SeedAsync(db, userManager, BuildConfiguration("Test-0nly!Passw0rd"), TestContext.Current.CancellationToken);

        ApplicationUser admin = db.Users.Should().ContainSingle().Subject;
        admin.Email.Should().Be("test-admin@example.com");
        admin.FirstName.Should().Be("Test");
        admin.LastName.Should().Be("Admin");
        (await userManager.IsInRoleAsync(admin, nameof(Roles.Admin))).Should().BeTrue();
    }

    #endregion

}
