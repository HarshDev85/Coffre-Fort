using Microsoft.EntityFrameworkCore.Design;

namespace Vault.Tests.Model;

/// <summary>
/// Tests of the <see cref="DesignTimeDbContextFactory"/> used by the EF Core Tools
/// ("dotnet ef migrations add", "dotnet ef database update", ...): they fail when a change breaks these commands.
/// </summary>
/// <remarks>
/// The factory locates "Server/appsettings.json" from its own source file ("[assembly: DesignTimeProject]"), not
/// from the current directory of the process: the tests use the real factory, without switching the current
/// directory, and can run in parallel with the other test classes.
/// </remarks>
public class DesignTimeDbContextFactoryTests
{

    #region helpers

    /// <summary>
    /// The design time factory of the application, exposing the path of the "appsettings.json" file it reads.
    /// </summary>
    private sealed class PathProbeFactory : DesignTimeDbContextFactory
    {

        /// <summary>
        /// Gets the path of the "appsettings.json" file read by the factory.
        /// </summary>
        /// <returns>The full path of the file.</returns>
        public string GetPath()
        {
            return GetAppSettingsFilePath();
        }

    }

    /// <summary>
    /// Get the absolute path of the "Server" project folder from the location of this source file.
    /// </summary>
    /// <param name="filePath">The path of this source file, filled by the compiler.</param>
    /// <returns>The absolute path of the "Server" project folder.</returns>
    private static string GetServerProjectDirectory([CallerFilePath] string filePath = null)
    {
        // <solution>/Tests/Model/<this file> => <solution>/Server
        string testsDirectory = Path.GetDirectoryName(Path.GetDirectoryName(filePath));
        return Path.GetFullPath(Path.Combine(testsDirectory, "..", "Server"));
    }

    #endregion

    #region tests

    /// <summary>
    /// The factory reads the "appsettings.json" file of the server project, located from the source file of the
    /// factory and not from the current directory of the process (the output folder of the tests).
    /// </summary>
    [Fact]
    public void GetAppSettingsFilePath_TargetsTheServerProject()
    {
        string path = new PathProbeFactory().GetPath();

        path.Should().Be(Path.Combine(GetServerProjectDirectory(), "appsettings.json"));
    }

    /// <summary>
    /// The factory creates the context of the application.
    /// </summary>
    [Fact]
    public void CreateDbContext_ReturnsAnApplicationDbContext()
    {
        IDesignTimeDbContextFactory<ApplicationDbContext> factory = new DesignTimeDbContextFactory();
        using ApplicationDbContext context = factory.CreateDbContext(Array.Empty<string>());

        context.Should().NotBeNull();
    }

    /// <summary>
    /// The migrations must be generated in the assembly holding the "Migrations" folder.
    /// </summary>
    [Fact]
    public void CreateDbContext_TargetsTheModelAssemblyForMigrations()
    {
        IDesignTimeDbContextFactory<ApplicationDbContext> factory = new DesignTimeDbContextFactory();
        using ApplicationDbContext context = factory.CreateDbContext(Array.Empty<string>());

        RelationalOptionsExtension.Extract(context.GetService<IDbContextOptions>()).MigrationsAssembly
            .Should().Be(typeof(ApplicationDbContext).Assembly.FullName);
    }

    /// <summary>
    /// Building the model is what every "dotnet ef" command starts with: it must not throw.
    /// </summary>
    [Fact]
    public void CreateDbContext_BuildsTheModelWithTheIdentityEntities()
    {
        IDesignTimeDbContextFactory<ApplicationDbContext> factory = new DesignTimeDbContextFactory();
        using ApplicationDbContext context = factory.CreateDbContext(Array.Empty<string>());

        string[] tableNames = context.Model.GetEntityTypes()
            .Select(entityType => entityType.GetTableName())
            .Where(tableName => tableName is not null)
            .ToArray();
        tableNames.Should().Contain("AspNetUsers", "the identity entities must be part of the model")
            .And.Contain("AspNetRoles", "the identity roles must be part of the model")
            .And.Contain("OpenIddictApplications", "\"UseOpenIddict\" must be applied to the model");
    }

    #endregion

}
