namespace Vault.Tests.Server;

/// <summary>
/// Tests of the server application started in memory (see <see cref="TestServer"/>).
/// </summary>
public class ServerHostTests : IClassFixture<TestServer>
{

    #region fields

    /// <summary>
    /// The server application, shared by the tests of this class.
    /// </summary>
    private readonly TestServer _server;

    #endregion

    #region constructors

    /// <summary>
    /// New instance.
    /// </summary>
    /// <param name="server">The server application, shared by the tests of this class.</param>
    public ServerHostTests(TestServer server)
    {
        _server = server;
    }

    #endregion

    #region tests

    /// <summary>
    /// The server starts and exposes its OpenID Connect configuration.
    /// </summary>
    [Fact]
    public async Task OpenIdConfiguration_IsServedAsync()
    {
        using HttpClient client = _server.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/.well-known/openid-configuration", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// The services of the server use the test database.
    /// </summary>
    [Fact]
    public void ApplicationDbContext_IsBoundToTheTestDatabase()
    {
        // The test is skipped when there is no test database ("LAGOON_TEST_DATABASE=none")
        _server.Database.EnsureAvailable();
        using IServiceScope scope = _server.Services.CreateScope();
        ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        db.Database.IsSqlite().Should().Be(_server.Database.Mode == LagoonTestDatabase.SqliteMode);
        db.Roles.Should().NotBeEmpty();
    }

    /// <summary>
    /// The impersonated identity of "appsettings.Development.json" references the admin account seeded at startup
    /// ("Seed:Admin" of "appsettings.json"): the "${...}" placeholders are expanded.
    /// </summary>
    [Fact]
    public void Impersonate_ReferencesTheSeededAdminAccount()
    {
        IConfiguration configuration = _server.Services.GetRequiredService<IConfiguration>();

        configuration["Impersonate:Login"].Should().NotBeNullOrEmpty().And.NotContain("${");
        configuration["Impersonate:Email"].Should().Be(configuration["Seed:Admin:Email"]).And.NotBeNullOrEmpty();
        configuration["Impersonate:FirstName"].Should().Be(configuration["Seed:Admin:FirstName"]).And.NotBeNullOrEmpty();
        configuration["Impersonate:LastName"].Should().Be(configuration["Seed:Admin:LastName"]).And.NotBeNullOrEmpty();
    }

    /// <summary>
    /// The policies of the application are granted to the roles declared in "Shared/Policies.cs".
    /// </summary>
    [Fact]
    public async Task UserAdministratorPolicy_IsGrantedToTheAdminRoleOnlyAsync()
    {
        using IServiceScope scope = _server.Services.CreateScope();
        IAuthorizationService authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        TestUser admin = TestUser.Create("admin").WithRoles(nameof(Roles.Admin));
        TestUser user = TestUser.Create("user").WithRoles(nameof(Roles.User));

        (await authorization.AuthorizeAsync(admin.ToPrincipal(), Policies.UserAdministrator)).Succeeded.Should().BeTrue();
        (await authorization.AuthorizeAsync(user.ToPrincipal(), Policies.UserAdministrator)).Succeeded.Should().BeFalse();
    }

    /* Example of the test of an API ("FooController", route "api/foos", protected by the "Policies.FooReader" policy)

    /// <summary>
    /// The API rejects the anonymous requests and the users without the policy, and returns the data of the
    /// test database to the others.
    /// </summary>
    [Fact]
    public async Task GetFoos_RequiresTheFooReaderPolicyAsync()
    {
        _server.Database.EnsureAvailable();
        await _server.Database.SeedAsync(db => db.Foos.Add(new Foo { Name = "first" }), TestContext.Current.CancellationToken);
        using HttpClient anonymous = _server.CreateClient();
        using HttpClient user = _server.CreateClient(TestUser.Create());
        // "GrantPolicies" grants a policy by its name; "WithRoles" evaluates the real policies of the application
        using HttpClient reader = _server.CreateClient(TestUser.Create().GrantPolicies(Policies.FooReader));

        (await anonymous.GetAsync("api/foos", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await user.GetAsync("api/foos", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await reader.GetAsync("api/foos", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    */

    #endregion

}
