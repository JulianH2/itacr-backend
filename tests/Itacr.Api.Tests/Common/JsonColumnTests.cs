using Itacr.Infrastructure.Persistence;

namespace Itacr.Api.Tests.Common;

public sealed class JsonColumnTests
{
    private sealed record Item(string Name, int Quantity);

    [Fact]
    public void ReadList_ShouldReturnAnEmptyList_WhenTheColumnIsNull()
    {
        // Act
        var items = JsonColumn.ReadList<Item>(null);

        // Assert
        Assert.Empty(items);
    }

    [Fact]
    public void ReadList_ShouldReturnAnEmptyList_WhenTheColumnHoldsTheJsonNull()
    {
        // Act
        var items = JsonColumn.ReadList<Item>("null");

        // Assert
        Assert.Empty(items);
    }

    [Fact]
    public void ReadList_ShouldReadEveryItemWithCamelCaseNames_WhenTheColumnHoldsAnArray()
    {
        // Act
        var items = JsonColumn.ReadList<Item>("""[{"name":"Combo Clásico","quantity":2},{"name":"Papas","quantity":1}]""");

        // Assert
        Assert.Equal([new Item("Combo Clásico", 2), new Item("Papas", 1)], items);
    }
}
