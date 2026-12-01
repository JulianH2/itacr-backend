using Dapper;
using Itacr.Application.Identity;
using Itacr.Domain.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Itacr.Api.Tests.Auth;

/// <summary>How a new employee is stored when the request did not carry the date of the privacy notice (ITACR-76).</summary>
public sealed class EmployeeRegistrationStorageTests(DatabaseFixture database) : DatabaseTest(database)
{
    private static readonly DateTime CreatedAt = new(2026, 11, 20, 18, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task RegisterAsync_ShouldStoreTheCreationDateAsTheDateOfTheNotice_WhenTheEmployeeHasNone()
    {
        // Arrange
        await using var factory = new AuthApiFactory(Database);
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IEmployeeRepository>();
        var employee = new Employee
        {
            FullName = "Ana López",
            Email = "ana.sin.aviso@itacr.test",
            Phone = "7711234567",
            Role = EmployeeRole.Waiter,
            PinHash = "hash",
            Status = EmployeeStatus.PendingApproval,
            PrivacyNoticeAcceptedAt = null,
            CreatedAt = CreatedAt,
            UpdatedAt = CreatedAt,
        };

        // Act
        var saved = await repository.RegisterAsync(employee, CancellationToken.None);

        // Assert
        Assert.True(saved);
        await using var connection = new SqlConnection(Database.ConnectionString);
        var accepted = await connection.QuerySingleAsync<DateTime?>(
            "SELECT PrivacyNoticeAcceptedAt FROM dbo.Employees WHERE Email = @Email;",
            new { employee.Email });
        Assert.Equal(CreatedAt, accepted);
    }
}
