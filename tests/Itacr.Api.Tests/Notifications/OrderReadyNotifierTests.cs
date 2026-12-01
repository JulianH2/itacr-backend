using Itacr.Application.Notifications;
using Itacr.Domain.Notifications;
using Microsoft.Extensions.Time.Testing;

namespace Itacr.Api.Tests.Notifications;

/// <summary>What the "order ready" notice says and to whom it goes, checked without the database or a push service (ITACR-76).</summary>
public sealed class OrderReadyNotifierTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 18, 0, 0, TimeSpan.Zero);
    private static readonly Guid OrderId = Guid.Parse("b2f0c6d2-0000-4000-8000-000000000001");
    private static readonly Guid NotificationId = Guid.Parse("d4f0c6d2-0000-4000-8000-000000000001");
    private static readonly Guid Waiter = Guid.Parse("a1f0c6d2-0000-4000-8000-000000000001");
    private static readonly Guid Customer = Guid.Parse("e5f0c6d2-0000-4000-8000-000000000001");

    private readonly StubSubscriptions _subscriptions = new();
    private readonly RecordingSender _sender = new();

    [Fact]
    public async Task NotifyAsync_ShouldNameTheTable_WhenTheOrderOfTheWaiterIsForATable()
    {
        // Arrange
        var notifier = CreateNotifier(new OrderReadyTarget(NotificationId, 12, "DineIn", 3, Waiter, null));

        // Act
        await notifier.NotifyAsync(OrderId, CancellationToken.None);

        // Assert
        var sent = Assert.Single(_sender.Sent);
        Assert.Equal("Orden #12 · Mesa 3 está lista para entregar.", sent.Message.Body);
        Assert.Equal($"/orders/detail/{OrderId}?notification={NotificationId}", sent.Message.Url);
    }

    [Fact]
    public async Task NotifyAsync_ShouldSayToGo_WhenTheOrderOfTheWaiterHasNoTable()
    {
        // Arrange
        var notifier = CreateNotifier(new OrderReadyTarget(NotificationId, 13, "TakeAway", null, Waiter, null));

        // Act
        await notifier.NotifyAsync(OrderId, CancellationToken.None);

        // Assert
        var sent = Assert.Single(_sender.Sent);
        Assert.Equal("Orden #13 · Para llevar está lista para entregar.", sent.Message.Body);
    }

    [Fact]
    public async Task NotifyAsync_ShouldOnlyGiveTheOrderNumber_WhenTheOrderBelongsToACustomer()
    {
        // Arrange
        var notifier = CreateNotifier(new OrderReadyTarget(NotificationId, 14, "MobileApp", null, null, Customer));

        // Act
        await notifier.NotifyAsync(OrderId, CancellationToken.None);

        // Assert
        var sent = Assert.Single(_sender.Sent);
        Assert.Equal("Tu pedido #14 está listo. Ya puedes pasar por él.", sent.Message.Body);
        Assert.Equal((null, Customer), _subscriptions.AskedFor);
    }

    [Fact]
    public async Task NotifyAsync_ShouldDeleteTheSubscription_WhenThePushServiceSaysItIsGone()
    {
        // Arrange
        _sender.Delivery = PushDelivery.Gone;
        var notifier = CreateNotifier(new OrderReadyTarget(NotificationId, 12, "DineIn", 3, Waiter, null));

        // Act
        await notifier.NotifyAsync(OrderId, CancellationToken.None);

        // Assert
        Assert.Equal(["https://push.example/one"], _subscriptions.Deleted);
    }

    [Fact]
    public async Task NotifyAsync_ShouldSendNothing_WhenTheNoticeWasAlreadyRecorded()
    {
        // Arrange
        var notifier = CreateNotifier(null);

        // Act
        await notifier.NotifyAsync(OrderId, CancellationToken.None);

        // Assert
        Assert.Empty(_sender.Sent);
    }

    private OrderReadyNotifier CreateNotifier(OrderReadyTarget? target) =>
        new(new StubNotifications(target), _subscriptions, _sender, new FakeTimeProvider(Now));

    private sealed class StubNotifications(OrderReadyTarget? target) : INotificationRepository
    {
        public Task CreateAsync(Notification notification, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<OrderReadyTarget?> CreateOrderReadyAsync(Guid orderId, DateTime now, CancellationToken cancellationToken) => Task.FromResult(target);

        public Task MarkReadAsync(Guid notificationId, DateTime now, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class StubSubscriptions : IPushSubscriptionRepository
    {
        public (Guid? Employee, Guid? Customer) AskedFor { get; private set; }

        public List<string> Deleted { get; } = [];

        public Task SaveForEmployeeAsync(Guid employeeId, PushSubscriptionKeys subscription, DateTime now, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> SaveForPickupOrderAsync(Guid clientOrderId, PushSubscriptionKeys subscription, DateTime now, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<IReadOnlyList<PushSubscriptionKeys>> GetByRecipientAsync(Guid? employeeId, Guid? customerId, CancellationToken cancellationToken)
        {
            AskedFor = (employeeId, customerId);
            return Task.FromResult<IReadOnlyList<PushSubscriptionKeys>>([new PushSubscriptionKeys("https://push.example/one", "p256dh", "auth")]);
        }

        public Task DeleteAsync(string endpoint, CancellationToken cancellationToken)
        {
            Deleted.Add(endpoint);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingSender : IPushSender
    {
        public PushDelivery Delivery { get; set; } = PushDelivery.Sent;

        public List<(PushSubscriptionKeys Subscription, PushMessage Message)> Sent { get; } = [];

        public Task<PushDelivery> SendAsync(PushSubscriptionKeys subscription, PushMessage message, CancellationToken cancellationToken)
        {
            Sent.Add((subscription, message));
            return Task.FromResult(Delivery);
        }
    }
}
