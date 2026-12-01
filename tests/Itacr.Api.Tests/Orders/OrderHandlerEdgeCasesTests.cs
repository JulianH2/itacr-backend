using Itacr.Api.Tests.Catalog;
using Itacr.Application.Catalog.GetProducts;
using Itacr.Application.Orders;
using Itacr.Application.Orders.CreateOrder;
using Itacr.Application.Orders.UndoOrderStatusChange;
using Itacr.Application.Orders.UpdateOrder;
using Itacr.Domain.Orders;
using Microsoft.Extensions.Time.Testing;

namespace Itacr.Api.Tests.Orders;

/// <summary>
/// The answers of the order use cases in the cases that only happen with two requests at once or with data that changed
/// between two reads, which the HTTP tests cannot provoke (ITACR-76).
/// </summary>
public sealed class OrderHandlerEdgeCasesTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 16, 18, 0, 0, TimeSpan.Zero);
    private static readonly Guid Soda = Guid.Parse("20000000-0000-0000-0000-000000000012");
    private static readonly Guid Waiter = Guid.Parse("a1f0c6d2-0000-4000-8000-000000000001");
    private static readonly Guid OtherWaiter = Guid.Parse("a1f0c6d2-0000-4000-8000-000000000003");
    private static readonly Guid Kitchen = Guid.Parse("a1f0c6d2-0000-4000-8000-000000000002");
    private static readonly Guid OrderId = Guid.Parse("b2f0c6d2-0000-4000-8000-000000000001");
    private static readonly Guid ClientOrderId = Guid.Parse("c3f0c6d2-0000-4000-8000-000000000001");

    [Fact]
    public async Task CreateOrderHandler_ShouldThrow_WhenTheSaveFailedAndTheWinningOrderCannotBeFound()
    {
        // Arrange
        var repository = new StubOrderRepository { CreateResult = false, ExistingAfterCreateAttempt = null };
        var handler = CreateOrderHandler(repository);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(TakeAwayCommand(), Waiter, CancellationToken.None));

        // Assert
        Assert.Contains(ClientOrderId.ToString(), exception.Message);
    }

    [Fact]
    public async Task CreateOrderHandler_ShouldReturnTheWinningOrder_WhenAnotherRequestOfTheSameWaiterSavedItFirst()
    {
        // Arrange
        var repository = new StubOrderRepository { CreateResult = false, ExistingAfterCreateAttempt = Placed(Waiter) };
        var handler = CreateOrderHandler(repository);

        // Act
        var result = await handler.HandleAsync(TakeAwayCommand(), Waiter, CancellationToken.None);

        // Assert
        Assert.False(result.Value.Created);
        Assert.Equal(OrderId, result.Value.Order.Id);
    }

    [Fact]
    public async Task CreateOrderHandler_ShouldAnswerThatAnotherWaiterPlacedIt_WhenTheWinningOrderBelongsToAnotherWaiter()
    {
        // Arrange
        var repository = new StubOrderRepository { CreateResult = false, ExistingAfterCreateAttempt = Placed(OtherWaiter) };
        var handler = CreateOrderHandler(repository);

        // Act
        var result = await handler.HandleAsync(TakeAwayCommand(), Waiter, CancellationToken.None);

        // Assert
        Assert.Equal(OrdersErrors.PlacedByAnotherWaiter, result.Error);
    }

    [Fact]
    public async Task CreateOrderHandler_ShouldAnswerThatAnotherWaiterPlacedIt_WhenTheOrderAlreadySavedHasNoWaiter()
    {
        // Arrange
        var repository = new StubOrderRepository { Existing = Placed(null) };
        var handler = CreateOrderHandler(repository);

        // Act
        var result = await handler.HandleAsync(TakeAwayCommand(), Waiter, CancellationToken.None);

        // Assert
        Assert.Equal(OrdersErrors.PlacedByAnotherWaiter, result.Error);
    }

    [Fact]
    public async Task UpdateOrderHandler_ShouldThrow_WhenTheOrderCannotBeReadAfterItWasModified()
    {
        // Arrange
        var repository = new StubOrderRepository { Detail = Detail(), DetailDisappearsAfterUpdate = true };
        var handler = new UpdateOrderHandler(
            repository,
            new StubDiningTableRepository(),
            new FakeCatalogRepository([], [new ProductResponse(Soda, Guid.NewGuid(), "Refresco de Cola", string.Empty, 29m, null, false)]),
            new FakeTimeProvider(Now),
            new UpdateOrderValidator());

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.HandleAsync(OrderId, new UpdateOrderCommand(null, [new CreateOrderItem(Soda, 1)]), Waiter, CancellationToken.None));

        // Assert
        Assert.Contains(OrderId.ToString(), exception.Message);
    }

    [Fact]
    public async Task UndoOrderStatusChangeHandler_ShouldAnswerNothingToUndo_WhenTheLastChangeIsNotTheCurrentStatus()
    {
        // Arrange
        var repository = new StubOrderRepository
        {
            Status = new OrderStatusState(OrderId, OrderStatus.InPreparation, null, new OrderStatusChange(OrderStatus.InPreparation, OrderStatus.Ready, Kitchen, Now.UtcDateTime)),
        };
        var handler = new UndoOrderStatusChangeHandler(repository, new FakeTimeProvider(Now));

        // Act
        var result = await handler.HandleAsync(OrderId, Kitchen, CancellationToken.None);

        // Assert
        Assert.Equal(OrdersErrors.NothingToUndo, result.Error);
    }

    [Fact]
    public async Task UndoOrderStatusChangeHandler_ShouldAnswerNothingToUndo_WhenTheStepIsOlderThanTheUndoWindow()
    {
        // Arrange
        var changedAt = Now.UtcDateTime - OrderStatusRules.UndoWindow - TimeSpan.FromSeconds(1);
        var repository = new StubOrderRepository
        {
            Status = new OrderStatusState(OrderId, OrderStatus.InPreparation, null, new OrderStatusChange(OrderStatus.New, OrderStatus.InPreparation, Kitchen, changedAt)),
        };
        var handler = new UndoOrderStatusChangeHandler(repository, new FakeTimeProvider(Now));

        // Act
        var result = await handler.HandleAsync(OrderId, Kitchen, CancellationToken.None);

        // Assert
        Assert.Equal(OrdersErrors.NothingToUndo, result.Error);
    }

    [Fact]
    public async Task UndoOrderStatusChangeHandler_ShouldAnswerThatAnotherEmployeeMadeIt_WhenTheStepHasNoRecordedEmployee()
    {
        // Arrange
        var repository = new StubOrderRepository
        {
            Status = new OrderStatusState(OrderId, OrderStatus.InPreparation, null, new OrderStatusChange(OrderStatus.New, OrderStatus.InPreparation, null, Now.UtcDateTime)),
        };
        var handler = new UndoOrderStatusChangeHandler(repository, new FakeTimeProvider(Now));

        // Act
        var result = await handler.HandleAsync(OrderId, Kitchen, CancellationToken.None);

        // Assert
        Assert.Equal(OrdersErrors.UndoByAnotherEmployee, result.Error);
    }

    [Fact]
    public async Task UndoOrderStatusChangeHandler_ShouldAnswerThatAnotherEmployeeMadeIt_WhenTheStepWasTakenBySomeoneElse()
    {
        // Arrange
        var repository = new StubOrderRepository
        {
            Status = new OrderStatusState(OrderId, OrderStatus.InPreparation, null, new OrderStatusChange(OrderStatus.New, OrderStatus.InPreparation, Kitchen, Now.UtcDateTime)),
        };
        var handler = new UndoOrderStatusChangeHandler(repository, new FakeTimeProvider(Now));

        // Act
        var result = await handler.HandleAsync(OrderId, OtherWaiter, CancellationToken.None);

        // Assert
        Assert.Equal(OrdersErrors.UndoByAnotherEmployee, result.Error);
    }

    private static CreateOrderHandler CreateOrderHandler(StubOrderRepository repository) => new(
        repository,
        new StubDiningTableRepository(),
        new FakeCatalogRepository([], [new ProductResponse(Soda, Guid.NewGuid(), "Refresco de Cola", string.Empty, 29m, null, false)]),
        new FakeTimeProvider(Now),
        new CreateOrderValidator());

    private static CreateOrderCommand TakeAwayCommand() => new(ClientOrderId, null, true, [new CreateOrderItem(Soda, 1)]);

    private static PlacedOrder Placed(Guid? waiterId) => new(
        OrderId,
        ClientOrderId,
        7,
        OrderChannel.TakeAway,
        OrderStatus.New,
        waiterId,
        null,
        29m,
        Now.UtcDateTime,
        [new PlacedOrderItem(Soda, "Refresco de Cola", 1, 29m, 29m)]);

    private static OrderDetail Detail() => new(
        OrderId,
        7,
        OrderChannel.TakeAway,
        OrderStatus.New,
        null,
        Waiter,
        29m,
        Now.UtcDateTime,
        Now.UtcDateTime,
        null,
        null,
        null,
        [new OrderDetailItem("Refresco de Cola", 1, 29m, 29m, null, null, [], [], Soda, null, null, [], [])],
        [],
        [new OrderStatusChange(null, OrderStatus.New, Waiter, Now.UtcDateTime)]);

    private sealed class StubDiningTableRepository : IDiningTableRepository
    {
        public Task<IReadOnlyList<DiningTable>> GetAllAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DiningTable>>([]);
    }
}
