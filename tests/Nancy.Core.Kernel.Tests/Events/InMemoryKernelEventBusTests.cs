using Nancy.Core.Abstractions.Events;
using Nancy.Core.Kernel.Events;

namespace Nancy.Core.Kernel.Tests.Events;

// 内存异步事件总线语义与边界单元测试
public sealed class InMemoryKernelEventBusTests
{
    private interface IDerivedMarker : IKernelEvent;

    private readonly record struct SampleAlarmEvent(string Code, DateTimeOffset OccurredAt) : IDerivedMarker;

    // 验证事件发布、接收以及显式幂等退订生效
    [Fact]
    public async Task PublishAndUnsubscribe_ShouldDeliverOnlyWhileSubscribed()
    {
        using var bus = new InMemoryKernelEventBus();
        var receivedCodes = new List<string>();

        var subscription = bus.Subscribe<SampleAlarmEvent>((evt, _) =>
        {
            receivedCodes.Add(evt.Code);
            return ValueTask.CompletedTask;
        });

        await bus.PublishAsync(new SampleAlarmEvent("E01", DateTimeOffset.UtcNow));
        subscription.Dispose();
        subscription.Dispose();
        await bus.PublishAsync(new SampleAlarmEvent("E02", DateTimeOffset.UtcNow));

        Assert.Equal(["E01"], receivedCodes);
    }

    // 验证多个异步处理器按订阅顺序串行等待完成
    [Fact]
    public async Task PublishAsync_MultipleHandlers_ShouldAwaitSequentiallyInOrder()
    {
        using var bus = new InMemoryKernelEventBus();
        var executionOrder = new List<int>();

        bus.Subscribe<SampleAlarmEvent>(async (_, _) =>
        {
            executionOrder.Add(1);
            await Task.Yield();
            executionOrder.Add(2);
        });

        bus.Subscribe<SampleAlarmEvent>((_, _) =>
        {
            executionOrder.Add(3);
            return ValueTask.CompletedTask;
        });

        await bus.PublishAsync(new SampleAlarmEvent("SEQ", DateTimeOffset.UtcNow));
        Assert.Equal([1, 2, 3], executionOrder);
    }

    // 验证处理器抛异常不阻断其余项并聚合抛出
    [Fact]
    public async Task PublishAsync_WhenHandlersThrow_ShouldContinueAndThrowAggregate()
    {
        using var bus = new InMemoryKernelEventBus();
        var invoked = new List<string>();

        bus.Subscribe<SampleAlarmEvent>((_, _) =>
        {
            invoked.Add("first");
            throw new InvalidOperationException("First failure.");
        });

        bus.Subscribe<SampleAlarmEvent>(async (_, _) =>
        {
            invoked.Add("second");
            await Task.Yield();
            throw new ArgumentException("Second failure.");
        });

        bus.Subscribe<SampleAlarmEvent>((_, _) =>
        {
            invoked.Add("third");
            return ValueTask.CompletedTask;
        });

        var aggregate = await Assert.ThrowsAsync<AggregateException>(async () =>
            await bus.PublishAsync(new SampleAlarmEvent("ERR", DateTimeOffset.UtcNow)));

        Assert.Equal(["first", "second", "third"], invoked);
        Assert.Equal(2, aggregate.InnerExceptions.Count);
    }

    // 验证事件只按精确类型匹配且不做基类型派发
    [Fact]
    public async Task PublishAsync_BaseInterfaceSubscriber_ShouldNotReceiveExactEvent()
    {
        using var bus = new InMemoryKernelEventBus();
        var baseTriggered = false;
        var exactTriggered = false;

        bus.Subscribe<IKernelEvent>((_, _) =>
        {
            baseTriggered = true;
            return ValueTask.CompletedTask;
        });

        bus.Subscribe<IDerivedMarker>((_, _) =>
        {
            baseTriggered = true;
            return ValueTask.CompletedTask;
        });

        bus.Subscribe<SampleAlarmEvent>((_, _) =>
        {
            exactTriggered = true;
            return ValueTask.CompletedTask;
        });

        await bus.PublishAsync(new SampleAlarmEvent("EXACT", DateTimeOffset.UtcNow));

        Assert.False(baseTriggered);
        Assert.True(exactTriggered);
    }

    // 验证派发中途令牌取消时终止后续处理器调用
    [Fact]
    public async Task PublishAsync_WhenCancelledMidStream_ShouldStopSubsequentHandlers()
    {
        using var bus = new InMemoryKernelEventBus();
        using var cts = new CancellationTokenSource();
        var invokedCount = 0;

        bus.Subscribe<SampleAlarmEvent>((_, _) =>
        {
            invokedCount++;
            cts.Cancel();
            return ValueTask.CompletedTask;
        });

        bus.Subscribe<SampleAlarmEvent>((_, _) =>
        {
            invokedCount++;
            return ValueTask.CompletedTask;
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await bus.PublishAsync(new SampleAlarmEvent("E99", DateTimeOffset.UtcNow), cts.Token));

        Assert.Equal(1, invokedCount);
    }

    // 验证总线销毁后拒绝继续订阅或发布
    [Fact]
    public async Task Dispose_ShouldRejectFurtherOperations()
    {
        var bus = new InMemoryKernelEventBus();
        bus.Dispose();

        Assert.Throws<ObjectDisposedException>(() =>
            bus.Subscribe<SampleAlarmEvent>((_, _) => ValueTask.CompletedTask));

        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await bus.PublishAsync(new SampleAlarmEvent("E00", DateTimeOffset.UtcNow)));
    }
}
