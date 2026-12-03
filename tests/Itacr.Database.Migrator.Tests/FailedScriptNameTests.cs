using DbUp.Engine;

namespace Itacr.Database.Migrator.Tests;

/// <summary>The name of the script that the migrator reports when an upgrade fails (ITACR-76).</summary>
public sealed class FailedScriptNameTests
{
    [Fact]
    public void FailedScriptName_ShouldReturnTheNameOfTheScript_WhenAScriptFailed()
    {
        // Arrange
        var script = new SqlScript("V002__orders.sql", "SELECT 1;");

        // Act
        var name = DatabaseMigrator.FailedScriptName(script);

        // Assert
        Assert.Equal("V002__orders.sql", name);
    }

    [Fact]
    public void FailedScriptName_ShouldReturnNull_WhenTheFailureIsOutsideAScript()
    {
        // Act
        var name = DatabaseMigrator.FailedScriptName(null);

        // Assert
        Assert.Null(name);
    }
}
