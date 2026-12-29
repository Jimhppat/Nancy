using Nancy.Core.Abstractions.Events;
using Nancy.Core.Kernel.Events;

namespace Nancy.Core.Kernel.Tests.Events;

// 内存异步事件总线单元测试
public sealed class InMemoryKernelEventBusTests
{
    private readonly record struct SampleAlarmEvent(string Code, DateTimeOffset OccurredAt) : IKernelEvent;

    // 验证事件发布、接收以及显式退订生效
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

    // 验证取消令牌在事件派发时正确传播
    [Fact]
    public async Task PublishAsync_WhenCancelled_ShouldThrowOperationCanceledException()
    {
        using var bus = new InMemoryKernelEventBus();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await bus.PublishAsync(new SampleAlarmEvent("E99", DateTimeOffset.UtcNow), cts.Token));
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
