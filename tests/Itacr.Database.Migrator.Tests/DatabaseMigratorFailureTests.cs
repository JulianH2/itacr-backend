using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Hosting;

namespace Itacr.Database.Migrator.Tests;

/// <summary>What the migrator reports, and what it leaves behind, when SQL Server refuses a step (ITACR-76).</summary>
[Collection(SqlServerCollection.Name)]
public sealed class DatabaseMigratorFailureTests(SqlServerFixture sqlServer)
{
    private const string InitialSchemaScript = "V001__initial_schema.sql";
    private const string LastEfCoreMigration = "20261002130000_AddFnGetProductsByCategory";
    private const string LoginPassword = "Reader#2026-only-for-tests!";

    [Fact]
    public async Task ShowStatusAsync_ShouldReportTheErrorAndFail_WhenTheDatabaseDoesNotExist()
    {
        // Arrange
        var logger = new RecordingLogger<DatabaseMigrator>();
        var connectionString = sqlServer.ConnectionStringFor(NewDatabaseName());
        var migrator = DatabaseMigratorTests.CreateMigrator(connectionString, Environments.Production, logger: logger);

        // Act
        var succeeded = await migrator.ShowStatusAsync(CancellationToken.None);

        // Assert
        Assert.False(succeeded);
        Assert.Contains(logger.Messages, message => message.StartsWith("The command stopped: SqlException", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_ShouldNameTheScriptThatFailed_WhenTheDatabaseAlreadyHasAConflictingTable()
    {
        // Arrange
        var connectionString = await sqlServer.CreateDatabaseAsync(NewDatabaseName());
        await using (var connection = new SqlConnection(connectionString))
        {
            await connection.ExecuteAsync("CREATE TABLE dbo.Categories (Id int NOT NULL);");
        }

        var logger = new RecordingLogger<DatabaseMigrator>();
        var migrator = DatabaseMigratorTests.CreateMigrator(connectionString, Environments.Production, logger: logger);

        // Act
        var succeeded = await migrator.RunAsync(CancellationToken.None);

        // Assert
        Assert.False(succeeded);
        Assert.Contains(logger.Messages, message => message.Contains($"Script {InitialSchemaScript} failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_ShouldFailWithoutAScriptName_WhenTheLoginCannotCreateTheJournal()
    {
        // Arrange
        var databaseName = NewDatabaseName();
        await sqlServer.CreateDatabaseAsync(databaseName);
        var readerConnectionString = await CreateReadOnlyLoginAsync(databaseName);
        var logger = new RecordingLogger<DatabaseMigrator>();
        var migrator = DatabaseMigratorTests.CreateMigrator(readerConnectionString, Environments.Production, logger: logger);

        // Act
        var succeeded = await migrator.RunAsync(CancellationToken.None);

        // Assert
        Assert.False(succeeded);
        Assert.Contains(logger.Messages, message => message.Contains("failed; the database was left at the last successful script", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_ShouldFailAndSayWhy_WhenTheBaselineOfAnEfCoreDatabaseCannotBeRecorded()
    {
        // Arrange
        var databaseName = NewDatabaseName();
        var adminConnectionString = await sqlServer.CreateDatabaseAsync(databaseName);
        await CreateEfCoreDatabaseAsync(adminConnectionString);
        var readerConnectionString = await CreateReadOnlyLoginAsync(databaseName);
        var logger = new RecordingLogger<DatabaseMigrator>();
        var migrator = DatabaseMigratorTests.CreateMigrator(readerConnectionString, Environments.Production, logger: logger);

        // Act
        var succeeded = await migrator.RunAsync(CancellationToken.None);

        // Assert
        Assert.False(succeeded);
        Assert.Contains(logger.Messages, message => message.Contains($"Could not mark {InitialSchemaScript} as executed", StringComparison.Ordinal));
    }

    /// <summary>A login that can read the database but not create tables, so the journal of the migrator cannot exist.</summary>
    private async Task<string> CreateReadOnlyLoginAsync(string databaseName)
    {
        var login = $"reader_{Guid.NewGuid():N}";
        await using (var server = new SqlConnection(sqlServer.ConnectionStringFor("master")))
        {
            await server.ExecuteAsync($"CREATE LOGIN [{login}] WITH PASSWORD = '{LoginPassword}', CHECK_POLICY = OFF;");
        }

        var admin = new SqlConnectionStringBuilder(sqlServer.ConnectionStringFor(databaseName));
        await using (var database = new SqlConnection(admin.ConnectionString))
        {
            await database.ExecuteAsync($"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE db_datareader ADD MEMBER [{login}];");
        }

        admin.UserID = login;
        admin.Password = LoginPassword;
        return admin.ConnectionString;
    }

    private static async Task CreateEfCoreDatabaseAsync(string connectionString)
    {
        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Scripts", "migrations", InitialSchemaScript));
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        foreach (var batch in script.Replace("\r\n", "\n").Split("\nGO\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            await connection.ExecuteAsync(batch);
        }

        await connection.ExecuteAsync(
            """
            CREATE TABLE dbo.__EFMigrationsHistory (MigrationId nvarchar(150) NOT NULL PRIMARY KEY, ProductVersion nvarchar(32) NOT NULL);
            INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion) VALUES (@LastAppliedMigration, N'10.0.12');
            """,
            new { LastAppliedMigration = LastEfCoreMigration });
    }

    private static string NewDatabaseName() => $"ItacrMigratorTests_{Guid.NewGuid():N}";
}
