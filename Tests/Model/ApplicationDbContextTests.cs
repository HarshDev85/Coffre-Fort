namespace Vault.Tests.Model;

/// <summary>
/// Tests of the database schema built from the <see cref="ApplicationDbContext"/> model.
/// </summary>
public class ApplicationDbContextTests
{

    /// <summary>
    /// The schema can be created and holds the roles of the application.
    /// </summary>
    [Fact]
    public void Schema_IsCreatedWithTheApplicationRoles()
    {
        using TestDatabase database = new();
        using ApplicationDbContext db = database.CreateDbContext();

        db.Roles.Select(role => role.Name).ToList().Should().Contain(Enum.GetNames<Roles>());
        db.Users.Should().BeEmpty();
    }

}
