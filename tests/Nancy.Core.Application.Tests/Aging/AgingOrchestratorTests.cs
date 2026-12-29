using Nancy.Core.Application.Aging.Events;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Services;
using Nancy.Core.Application.Tests.Fakes;
using Nancy.Core.Domain.Aging;
using Nancy.Core.Kernel.Events;

namespace Nancy.Core.Application.Tests.Aging;

// 老化用例编排器端口联动与故障保护测试
public sealed class AgingOrchestratorTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);

    // 验证启动、防抖采样、合格断电与工位复用
    [Fact]
    public async Task FullAgingLifecycle_ShouldPassPowerOffPublishEventsAndAllowSlotReuse()
    {
        using var eventBus = new InMemoryKernelEventBus();
        var powerPort = new FakeSlotPowerPort();
        var resultSink = new FakeResultSinkPort();
        var clock = new ManualTimeProvider(BaseTime);
        var events = new List<AgingSessionStateChangedEvent>();

        using var sub = eventBus.Subscribe<AgingSessionStateChangedEvent>((evt, _) =>
        {
            events.Add(evt);
            return ValueTask.CompletedTask;
        });

        using var orchestrator = new AgingOrchestrator(eventBus, powerPort, resultSink, clock);
        var spec = CreateTwoItemSpecification();

        await orchestrator.StartSessionAsync(5, "DUT-105", spec);
        await orchestrator.StartSessionAsync(2, "DUT-102", spec);

        Assert.True(powerPort.IsPowered(5));
        Assert.True(powerPort.IsPowered(2));
        Assert.True(orchestrator.TryResolveItemIndex(2, "Voltage", out var vIdx));
        Assert.True(orchestrator.TryResolveItemIndex(2, "Current", out var cIdx));

        var t1 = clock.Advance(TimeSpan.FromSeconds(10));
        AgingSamplePoint[] batch =
        [
            new(2, vIdx, 5.0, t1),
            new(2, cIdx, 1.2, t1),
            new(5, vIdx, 5.0, t1),
            new(5, cIdx, 1.1, t1)
        ];
        Assert.Equal(4, await orchestrator.IngestBatchAsync(batch));

        // 模拟工位2短暂欠压2秒后恢复达标
        var t2 = clock.Advance(TimeSpan.FromSeconds(5));
        await orchestrator.IngestSampleAsync(new AgingSamplePoint(2, vIdx, 4.1, t2));
        var t3 = clock.Advance(TimeSpan.FromSeconds(2));
        await orchestrator.IngestSampleAsync(new AgingSamplePoint(2, vIdx, 5.0, t3));

        // 未满60秒前批量结算不应完结任何工位
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(0, await orchestrator.SettleDueSessionsAsync());

        // 校验快照按工位号升序输出且单项最新值准确
        var slotBuffer = new AgingSlotSnapshot[4];
        Assert.Equal(2, orchestrator.CopySlotSnapshots(slotBuffer));
        Assert.Equal(2, slotBuffer[0].SlotId);
        Assert.Equal(5, slotBuffer[1].SlotId);

        var itemBuffer = new AgingItemStatus[4];
        Assert.Equal(2, orchestrator.CopyItemStatuses(2, itemBuffer));
        Assert.Equal(5.0, itemBuffer[vIdx].LastValue);

        // 满时长后结算应自动断电、归档与广播事件
        clock.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(2, await orchestrator.SettleDueSessionsAsync());
        Assert.False(powerPort.IsPowered(2));
        Assert.False(powerPort.IsPowered(5));
        Assert.Equal(2, resultSink.Results.Count);
        Assert.All(resultSink.Results, item => Assert.Equal(AgingState.Passed, item.FinalState));
        Assert.Equal(4, events.Count);

        // 终态工位允许换上新产品重新启动老化
        await orchestrator.StartSessionAsync(2, "DUT-202", spec);
        Assert.True(powerPort.IsPowered(2));
        Assert.Equal(2, orchestrator.SlotCount);
    }

    // 验证连续不良超阈值断电并兼容滞后采样
    [Fact]
    public async Task ContinuousFailure_ShouldCutPowerImmediatelyAndIgnoreLateSamples()
    {
        using var eventBus = new InMemoryKernelEventBus();
        var powerPort = new FakeSlotPowerPort();
        var resultSink = new FakeResultSinkPort();
        var clock = new ManualTimeProvider(BaseTime);
        AgingSessionStateChangedEvent? lastEvent = null;

        using var sub = eventBus.Subscribe<AgingSessionStateChangedEvent>((evt, _) =>
        {
            lastEvent = evt;
            return ValueTask.CompletedTask;
        });

        using var orchestrator = new AgingOrchestrator(eventBus, powerPort, resultSink, clock);
        var spec = new AgingSpecification(
            TimeSpan.FromSeconds(60),
            [new TestItemRule("Current", 0.5, 2.0, TimeSpan.FromSeconds(5))]);

        await orchestrator.StartSessionAsync(0, "DUT-FAIL", spec);

        var t1 = clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(
            AgingState.Running,
            await orchestrator.IngestSampleAsync(new AgingSamplePoint(0, 0, 3.2, t1)));

        var t2 = clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(
            AgingState.Failed,
            await orchestrator.IngestSampleAsync(new AgingSamplePoint(0, 0, 3.5, t2)));

        Assert.False(powerPort.IsPowered(0));
        Assert.Single(resultSink.Results);
        Assert.Equal(AgingState.Failed, resultSink.Results[0].FinalState);
        Assert.Equal(3.5, lastEvent?.Failure?.TriggeringValue);

        // 在途滞后采样应返回终态且不触发重复断电
        var t3 = clock.Advance(TimeSpan.FromMilliseconds(20));
        Assert.Equal(
            AgingState.Failed,
            await orchestrator.IngestSampleAsync(new AgingSamplePoint(0, 0, 1.0, t3)));
        Assert.Equal(["on:0", "off:0"], powerPort.Operations);
    }

    // 验证人工中止、重复启动拦截与上电回滚
    [Fact]
    public async Task AbortAndStartupFailures_ShouldEnforceHardwareSafetyInvariants()
    {
        using var eventBus = new InMemoryKernelEventBus();
        var powerPort = new FakeSlotPowerPort();
        var resultSink = new FakeResultSinkPort();
        var clock = new ManualTimeProvider(BaseTime);

        using var orchestrator = new AgingOrchestrator(eventBus, powerPort, resultSink, clock);
        var spec = CreateTwoItemSpecification();

        // 上电失败不得注册幽灵工位
        powerPort.NextPowerOnException = new IOException("Relay timeout.");
        await Assert.ThrowsAsync<IOException>(() =>
            orchestrator.StartSessionAsync(1, "DUT-ERR", spec).AsTask());
        Assert.Equal(0, orchestrator.SlotCount);
        Assert.False(orchestrator.TryGetSlotSnapshot(1, out _));

        // 正常启动后禁止同工位并发重复启动
        await orchestrator.StartSessionAsync(1, "DUT-OK", spec);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orchestrator.StartSessionAsync(1, "DUT-DUP", spec).AsTask());

        // 人工中止应切断电源并归档Aborted终态
        clock.Advance(TimeSpan.FromSeconds(12));
        await orchestrator.AbortSessionAsync(1);
        Assert.False(powerPort.IsPowered(1));
        Assert.Single(resultSink.Results);
        Assert.Equal(AgingState.Aborted, resultSink.Results[0].FinalState);

        // 启动事件订阅方抛异常时必须紧急回滚断电
        using var faultySub = eventBus.Subscribe<AgingSessionStateChangedEvent>((_, _) =>
            throw new InvalidOperationException("Subscriber fault."));

        await Assert.ThrowsAsync<AggregateException>(() =>
            orchestrator.StartSessionAsync(3, "DUT-ROLLBACK", spec).AsTask());
        Assert.False(powerPort.IsPowered(3));
    }

    // 验证采集时钟超前宿主机时结算与中止安全
    [Fact]
    public async Task HardwareClockAheadOfHost_ShouldNotCrashSettleOrEmergencyAbort()
    {
        using var eventBus = new InMemoryKernelEventBus();
        var powerPort = new FakeSlotPowerPort();
        var resultSink = new FakeResultSinkPort();
        var hostClock = new ManualTimeProvider(BaseTime);

        await using var orchestrator = new AgingOrchestrator(eventBus, powerPort, resultSink, hostClock);
        var spec = new AgingSpecification(
            TimeSpan.FromSeconds(60),
            [new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5))]);

        await orchestrator.StartSessionAsync(0, "DUT-SKEW", spec);

        // 模拟采集卡晶振时间比宿主机时钟快200毫秒
        var skewedSampleTime = hostClock.GetUtcNow().AddMilliseconds(200);
        await orchestrator.IngestSampleAsync(new AgingSamplePoint(0, 0, 5.0, skewedSampleTime));

        Assert.Equal(0, await orchestrator.SettleDueSessionsAsync());
        Assert.False(await orchestrator.TrySettleSlotAsync(0));

        await orchestrator.AbortSessionAsync(0);
        Assert.False(powerPort.IsPowered(0));
        Assert.Equal(skewedSampleTime, resultSink.Results[0].CompletedAt);
    }

    // 验证批量采样中途不良断电后续跑其余采样
    [Fact]
    public async Task BatchFailureMidStream_ShouldCutFailedSlotAndContinueRemainingSamples()
    {
        using var eventBus = new InMemoryKernelEventBus();
        var powerPort = new FakeSlotPowerPort();
        var resultSink = new FakeResultSinkPort();
        var clock = new ManualTimeProvider(BaseTime);

        using var orchestrator = new AgingOrchestrator(eventBus, powerPort, resultSink, clock);
        var zeroDebounceSpec = new AgingSpecification(
            TimeSpan.FromSeconds(60),
            [new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.Zero)]);

        await orchestrator.StartSessionAsync(0, "DUT-BAD", zeroDebounceSpec);
        await orchestrator.StartSessionAsync(1, "DUT-GOOD", zeroDebounceSpec);

        var t1 = clock.Advance(TimeSpan.FromSeconds(5));
        AgingSamplePoint[] batch =
        [
            new(0, 0, 6.5, t1),
            new(0, 0, 5.0, t1),
            new(1, 0, 5.0, t1)
        ];

        var processed = await orchestrator.IngestBatchAsync(batch);
        Assert.Equal(2, processed);
        Assert.False(powerPort.IsPowered(0));
        Assert.True(powerPort.IsPowered(1));
        Assert.True(orchestrator.TryGetSlotSnapshot(1, out var slot1));
        Assert.True(slot1.AreAllItemsVerified);
    }

    // 验证断电异常时仍保障结果归档与事件广播
    [Fact]
    public async Task TerminalPowerOffException_ShouldStillArchiveAndPublishBeforeRethrowing()
    {
        using var eventBus = new InMemoryKernelEventBus();
        var powerPort = new FakeSlotPowerPort();
        var resultSink = new FakeResultSinkPort();
        var clock = new ManualTimeProvider(BaseTime);
        var receivedEvents = new List<AgingSessionStateChangedEvent>();

        using var sub = eventBus.Subscribe<AgingSessionStateChangedEvent>((evt, _) =>
        {
            receivedEvents.Add(evt);
            return ValueTask.CompletedTask;
        });

        using var orchestrator = new AgingOrchestrator(eventBus, powerPort, resultSink, clock);
        var spec = new AgingSpecification(
            TimeSpan.FromSeconds(60),
            [new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.Zero)]);

        await orchestrator.StartSessionAsync(0, "DUT-HWERR", spec);
        powerPort.NextPowerOffException = new IOException("Contactor stuck.");

        var t1 = clock.Advance(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAsync<IOException>(() =>
            orchestrator.IngestSampleAsync(new AgingSamplePoint(0, 0, 0.0, t1)).AsTask());

        Assert.Single(resultSink.Results);
        Assert.Equal(AgingState.Failed, receivedEvents[^1].CurrentState);
    }

    // 构建包含电压与电流两项防抖规则的测试规格
    private static AgingSpecification CreateTwoItemSpecification() =>
        new(
            TimeSpan.FromSeconds(60),
            [
                new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5)),
                new TestItemRule("Current", 0.5, 2.0, TimeSpan.FromSeconds(5))
            ]);
}
