namespace Vault.Tests.Helpers;

/// <summary>
/// Starts the server application in memory, on its own test database (see <see cref="TestDatabase"/>), to send
/// HTTP requests to it without network nor deployment. Share it between the tests of a class with "IClassFixture".
/// </summary>
/// <remarks>
/// "CreateClient()" sends anonymous requests; "CreateClient(TestUser)" sends them as a simulated user, with its
/// roles or the policies granted to it. Override "ConfigureWebHost" here (calling the base method first) to
/// replace services of the application by test doubles.
/// </remarks>
public class TestServer : LagoonTestServer<Vault.Server.Program, ApplicationDbContext>
{ }
