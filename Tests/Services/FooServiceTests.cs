namespace Vault.Tests.Services;

/* Example

/// <summary>
/// Tests of the <see cref="FooService"/> (add "using Vault.Services.Business;").
/// </summary>
public class FooServiceTests
{

    /// <summary>
    /// A service is tested against the test database.
    /// </summary>
    [Fact]
    public void DoFoo_DoesTheThing()
    {
        using TestDatabase database = new();
        using ApplicationDbContext db = database.CreateDbContext();
        FooService service = new(db);

        service.DoFoo();

        db.Foos.Should().ContainSingle();
    }

}

*/
