using Itacr.Application.Notifications;
using Itacr.Domain.Notifications;
using Itacr.Infrastructure.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Itacr.Api.Tests.Notifications;

/// <summary>The background service that sends the "order ready" notices: one failure never stops the next order (ITACR-76).</summary>
public sealed class OrderReadyNotificationServiceTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly Guid FirstOrder = Guid.Parse("b2f0c6d2-0000-4000-8000-000000000001");
    private static readonly Guid SecondOrder = Guid.Parse("b2f0c6d2-0000-4000-8000-000000000002");

    [Fact]
    public async Task ExecuteAsync_ShouldLogTheErrorAndKeepGoing_WhenTheNoticeOfAnOrderFails()
    {
        // Arrange
        var notifications = new ScriptedNotifications(failFor: FirstOrder);
        var logger = new RecordingLogger();
        var queue = new OrderReadyQueue();
        using var service = new OrderReadyNotificationService(queue, ScopeFactory(notifications), logger);
        queue.Enqueue(FirstOrder);
        queue.Enqueue(SecondOrder);

        // Act
        await service.StartAsync(CancellationToken.None);
        await notifications.WaitForAsync(SecondOrder).WaitAsync(Wait);
        await service.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal([FirstOrder, SecondOrder], notifications.Asked);
        var error = Assert.Single(logger.Errors);
        Assert.Contains(FirstOrder.ToString(), error);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldStopWithoutLoggingAnError_WhenTheServiceIsStoppedWhileANoticeIsBeingSent()
    {
        // Arrange
        var notifications = new ScriptedNotifications(blockFor: FirstOrder);
        var logger = new RecordingLogger();
        var queue = new OrderReadyQueue();
        using var service = new OrderReadyNotificationService(queue, ScopeFactory(notifications), logger);
        queue.Enqueue(FirstOrder);

        // Act
        await service.StartAsync(CancellationToken.None);
        await notifications.WaitForAsync(FirstOrder).WaitAsync(Wait);
        await service.StopAsync(CancellationToken.None);

        // Assert
        Assert.Empty(logger.Errors);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldSendWhatIsLeftAndFinish_WhenTheQueueIsCompleted()
    {
        // Arrange
        var notifications = new ScriptedNotifications();
        var logger = new RecordingLogger();
        var queue = new OrderReadyQueue();
        using var service = new OrderReadyNotificationService(queue, ScopeFactory(notifications), logger);
        queue.Enqueue(FirstOrder);
        queue.Complete();

        // Act
        await service.StartAsync(CancellationToken.None);
        var execution = service.ExecuteTask!;
        await execution.WaitAsync(Wait);

        // Assert
        Assert.True(execution.IsCompletedSuccessfully);
        Assert.Equal([FirstOrder], notifications.Asked);
        Assert.Empty(logger.Errors);
    }

    private static IServiceScopeFactory ScopeFactory(ScriptedNotifications notifications)
    {
        var services = new ServiceCollection();
        services.AddSingleton<INotificationRepository>(notifications);
        services.AddSingleton<IPushSubscriptionRepository, NoSubscriptions>();
        services.AddSingleton<IPushSender, NeverSender>();
        services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 11, 20, 18, 0, 0, TimeSpan.Zero)));
        services.AddScoped<OrderReadyNotifier>();
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    private sealed class ScriptedNotifications(Guid? failFor = null, Guid? blockFor = null) : INotificationRepository
    {
        private readonly object _lock = new();
        private readonly List<(Guid Order, TaskCompletionSource Seen)> _waiters = [];

        public List<Guid> Asked { get; } = [];

        public Task WaitForAsync(Guid orderId)
        {
            lock (_lock)
            {
                if (Asked.Contains(orderId))
                {
                    return Task.CompletedTask;
                }

                var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiters.Add((orderId, seen));
                return seen.Task;
            }
        }

        public Task CreateAsync(Notification notification, CancellationToken cancellationToken) => Task.CompletedTask;

        public async Task<OrderReadyTarget?> CreateOrderReadyAsync(Guid orderId, DateTime now, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                Asked.Add(orderId);
                foreach (var waiter in _waiters.Where(waiter => waiter.Order == orderId))
                {
                    waiter.Seen.TrySetResult();
                }
            }

            if (orderId == failFor)
            {
                throw new InvalidOperationException("The database is not reachable.");
            }

            if (orderId == blockFor)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return null;
        }

        public Task MarkReadAsync(Guid notificationId, DateTime now, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class NoSubscriptions : IPushSubscriptionRepository
    {
        public Task SaveForEmployeeAsync(Guid employeeId, PushSubscriptionKeys subscription, DateTime now, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> SaveForPickupOrderAsync(Guid clientOrderId, PushSubscriptionKeys subscription, DateTime now, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<IReadOnlyList<PushSubscriptionKeys>> GetByRecipientAsync(Guid? employeeId, Guid? customerId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PushSubscriptionKeys>>([]);

        public Task DeleteAsync(string endpoint, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class NeverSender : IPushSender
    {
        public Task<PushDelivery> SendAsync(PushSubscriptionKeys subscription, PushMessage message, CancellationToken cancellationToken) =>
            Task.FromResult(PushDelivery.Sent);
    }

    private sealed class RecordingLogger : ILogger<OrderReadyNotificationService>
    {
        public List<string> Errors { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
            {
                lock (Errors)
                {
                    Errors.Add(formatter(state, exception));
                }
            }
        }
    }
}
