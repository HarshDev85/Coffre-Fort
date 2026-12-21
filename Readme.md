# Vault / Mon coffre-fort

## Development

The default admin account is described by the `Seed:Admin` section of `Server/appsettings.json`
(`Email`, `FirstName`, `LastName`, and `UserName` when the users are identified by their user name). It is
created at startup only when its password (`Seed:Admin:Password`) is defined. The password key is only in
`Server/appsettings.Development.json`, as a reference to the `DEV_APP_PWD` secret: run in the `Server` folder
(user secrets shared by `Server`, `Model` and `Batch`):

```bash
dotnet user-secrets set "DEV_APP_PWD" "<password>"
```

Elsewhere, define the `Seed__Admin__Password` environment variable (or a vault entry).
`lgn new` generates this password and stores it as a user secret; read it again with
`dotnet user-secrets list` in the `Server` folder.

The admin account signs in with its e-mail address (`Seed:Admin:Email`) when users are identified by
e-mail, with its user name (`Seed:Admin:UserName`) otherwise.

To skip the login page in development, set `"Impersonate": { "Enabled": true }` in
`Server/appsettings.Development.json`: the application opens with the identity described in that
section (`Login`, `Email`, `FirstName`, `LastName`, `Claims`), which references the admin account
(`${Seed:Admin:Email}`, ...). Debug builds only.

## Tests

The `Tests` project holds the unit tests of the application (xUnit v3, AwesomeAssertions, bUnit through
`Lagoon.Testing.UI`, server and database through `Lagoon.Testing.Server`). They need neither a browser nor a
database server: by default the database is an in-memory SQLite database (`Tests/Helpers/TestDatabase.cs`),
whatever the database provider of the application, and the server is started in memory
(`Tests/Helpers/TestServer.cs`), where the API are called as simulated users (`TestUser`).

```bash
dotnet test
```

- `dotnet test --coverage` collects the code coverage.
- `dotnet test --filter-class "*DataSeeder*"` runs a subset (also `--filter-method`, `--filter-namespace`).

The tests run on Microsoft Testing Platform (see `global.json`).

The `LAGOON_TEST_DATABASE` environment variable selects the database of the tests, without changing them:

- `sqlite` (default): in-memory SQLite database, whose schema is created from the model (the migrations are not run).
- `docker`: the database engine of the application in a Docker container, with the migrations of the application
  (needs Docker; not available when the application uses SQLite).
- `none`: the tests using the database are skipped.
