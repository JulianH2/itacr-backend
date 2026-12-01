using Itacr.Database.Migrator.Seeding;
using Itacr.Domain.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Itacr.Database.Migrator.Tests.Seeding;

public sealed class EmployeeSeedPlanTests
{
    private static readonly SeedOptions ValidManager = new()
    {
        ManagerName = "Gerente Inicial",
        ManagerEmail = "gerente@itacr.example",
        ManagerPin = "4821",
    };

    private static readonly HashSet<string> NoEmails = [];

    private static readonly string[] PendingTestEmails = ["gerente@itacr.test", "pendiente@itacr.test"];
    private static readonly string[] WaiterAndKitchenTestEmails = ["mesero@itacr.test", "cocina@itacr.test"];
    private static readonly string[] AllTestEmails = ["mesero@itacr.test", "cocina@itacr.test", "gerente@itacr.test", "pendiente@itacr.test"];

    [Fact]
    public void Build_ShouldReturnAnActiveEmployeePerRoleAndAPendingWaiter_WhenEnvironmentIsDevelopment()
    {
        // Arrange
        var plan = CreatePlan();

        // Act
        var employees = plan.Build(isDevelopment: true, NoEmails, hasManager: false);

        // Assert
        Assert.Equal(4, employees.Count);
        var active = employees.Where(employee => employee.Status == EmployeeStatus.Active).ToList();
        Assert.Equivalent(new[] { EmployeeRole.Waiter, EmployeeRole.Kitchen, EmployeeRole.Manager }, active.Select(employee => employee.Role));
        var pending = Assert.Single(employees, employee => employee.Status == EmployeeStatus.PendingApproval);
        Assert.Equal(EmployeeRole.Waiter, pending.Role);
        Assert.All(employees, employee => Assert.Equal("Itacr2026!", employee.Password));
    }

    [Fact]
    public void Build_ShouldSkipEmployeesThatAlreadyExist_WhenEnvironmentIsDevelopment()
    {
        // Arrange
        var plan = CreatePlan();
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "MESERO@itacr.test", "cocina@itacr.test" };

        // Act
        var employees = plan.Build(isDevelopment: true, existing, hasManager: true);

        // Assert
        Assert.Equivalent(PendingTestEmails, employees.Select(employee => employee.Email));
    }

    [Fact]
    public void BuildMissingPasswords_ShouldReturnTheTestEmployeesWithoutPassword_WhenEnvironmentIsDevelopment()
    {
        // Arrange (ITACR-47): a local database seeded before 2 October 2026.
        var plan = CreatePlan();
        var withoutPassword = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "MESERO@itacr.test", "cocina@itacr.test", "gerente@itacr.example" };

        // Act
        var employees = EmployeeSeedPlan.BuildMissingPasswords(isDevelopment: true, withoutPassword);

        // Assert
        Assert.Equivalent(WaiterAndKitchenTestEmails, employees.Select(employee => employee.Email));
        Assert.All(employees, employee => Assert.Equal("Itacr2026!", employee.Password));
    }

    [Fact]
    public void BuildMissingPasswords_ShouldReturnNothing_WhenEnvironmentIsNotDevelopmentEvenWithTestEmployees()
    {
        // Arrange
        var plan = CreatePlan(new SeedOptions { TestEmployees = true });
        var withoutPassword = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "mesero@itacr.test" };

        // Act
        var employees = EmployeeSeedPlan.BuildMissingPasswords(isDevelopment: false, withoutPassword);

        // Assert
        Assert.Empty(employees);
    }

    [Fact]
    public void Build_ShouldReturnTheTestEmployees_WhenTestEmployeesIsEnabledOutsideDevelopment()
    {
        // Arrange
        var plan = CreatePlan(new SeedOptions { TestEmployees = true });

        // Act
        var employees = plan.Build(isDevelopment: false, NoEmails, hasManager: false);

        // Assert
        Assert.Equivalent(AllTestEmails, employees.Select(employee => employee.Email));
    }

    [Fact]
    public void Build_ShouldReturnOnlyTheConfiguredManager_WhenEnvironmentIsProduction()
    {
        // Arrange
        var plan = CreatePlan(ValidManager);

        // Act
        var employees = plan.Build(isDevelopment: false, NoEmails, hasManager: false);

        // Assert
        var manager = Assert.Single(employees);
        Assert.Equal(EmployeeRole.Manager, manager.Role);
        Assert.Equal(EmployeeStatus.Active, manager.Status);
        Assert.Equal(ValidManager.ManagerEmail, manager.Email);
        Assert.Equal(ValidManager.ManagerPin, manager.Pin);
        Assert.Null(manager.Password);
    }

    [Fact]
    public void Build_ShouldReturnNothing_WhenProductionSettingsAreMissing()
    {
        // Arrange
        var plan = CreatePlan();

        // Act
        var employees = plan.Build(isDevelopment: false, NoEmails, hasManager: false);

        // Assert
        Assert.Empty(employees);
    }

    [Theory]
    [InlineData(null, "g@itacr.example", "4821")]
    [InlineData("Gerente", null, "4821")]
    [InlineData("Gerente", "g@itacr.example", null)]
    [InlineData("  ", "g@itacr.example", "4821")]
    public void Build_ShouldReturnNothing_WhenAnyManagerSettingIsMissing(string? name, string? email, string? pin)
    {
        // Arrange
        var plan = CreatePlan(new SeedOptions { ManagerName = name, ManagerEmail = email, ManagerPin = pin });

        // Act
        var employees = plan.Build(isDevelopment: false, NoEmails, hasManager: false);

        // Assert
        Assert.Empty(employees);
    }

    [Theory]
    [InlineData("12a4")]
    [InlineData("123")]
    public void Build_ShouldReturnNothing_WhenProductionPinIsNotFourDigits(string pin)
    {
        // Arrange
        var plan = CreatePlan(new SeedOptions { ManagerName = "Gerente", ManagerEmail = "g@itacr.example", ManagerPin = pin });

        // Act
        var employees = plan.Build(isDevelopment: false, NoEmails, hasManager: false);

        // Assert
        Assert.Empty(employees);
    }

    [Fact]
    public void Build_ShouldReturnNothing_WhenAManagerAlreadyExists()
    {
        // Arrange
        var plan = CreatePlan(ValidManager);

        // Act
        var employees = plan.Build(isDevelopment: false, NoEmails, hasManager: true);

        // Assert
        Assert.Empty(employees);
    }

    [Fact]
    public void Build_ShouldReturnNothing_WhenTheManagerEmailBelongsToAnotherEmployee()
    {
        // Arrange
        var plan = CreatePlan(ValidManager);
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "GERENTE@itacr.example" };

        // Act
        var employees = plan.Build(isDevelopment: false, existing, hasManager: false);

        // Assert
        Assert.Empty(employees);
    }

    private static EmployeeSeedPlan CreatePlan(SeedOptions? options = null) =>
        new(Options.Create(options ?? new SeedOptions()), NullLogger<EmployeeSeedPlan>.Instance);
}
