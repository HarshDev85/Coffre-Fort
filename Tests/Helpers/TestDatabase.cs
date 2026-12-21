namespace Vault.Tests.Helpers;

/// <summary>
/// A test database holding the schema of the application, isolated from the other test databases. The database
/// lives as long as this instance: create one per test (or per test class) and dispose it at the end.
/// </summary>
/// <remarks>
/// The "LAGOON_TEST_DATABASE" environment variable selects the database, without changing the tests:
/// "sqlite" (default) is an in-memory SQLite database whose schema is created from the model, whatever the
/// database provider of the application: the tests need no database server; "docker" runs the database engine
/// of the application in a Docker container, with the migrations; "none" skips the tests using the database.
/// Override "ConfigureDbContext" here to complete the options of the database contexts of the tests.
/// </remarks>
public class TestDatabase : LagoonTestDatabase<ApplicationDbContext>
{ }
