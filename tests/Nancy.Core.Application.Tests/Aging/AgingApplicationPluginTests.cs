using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Application.Tests.Fakes;
using Nancy.Core.Domain.Aging;
using Nancy.Core.Kernel;

namespace Nancy.Core.Application.Tests.Aging;

// 老化应用插件与微内核引擎端到端集成测试
public sealed class AgingApplicationPluginTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);

    private sealed class FakeHardwareAdapterPlugin(
        FakeSlotPowerPort powerPort,
        FakeResultSinkPort resultSink,
        FakeCheckpointPort checkpointPort) : IPlugin
    {
        public PluginDescriptor Descriptor { get; } = new(
            "nancy.aging.hardware.fake",
            "Fake Aging Hardware Adapter",
            new Version(1, 0, 0),
            providedServices:
            [
                typeof(IAgingSlotPowerPort),
                typeof(IAgingResultSinkPort),
                typeof(IAgingCheckpointPort),
            ]);

        // 注册电源控制、结果归档与检查点输出端口
        public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
        {
            context.Services.Register<IAgingSlotPowerPort>(powerPort);
            context.Services.Register<IAgingResultSinkPort>(resultSink);
            context.Services.Register<IAgingCheckpointPort>(checkpointPort);
            return Task.CompletedTask;
        }

        // 启动模拟硬件驱动插件
        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        // 停止模拟硬件驱动插件
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        // 释放模拟硬件驱动插件资源
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // 验证微内核端口装配、停机断电保护与重启恢复
    [Fact]
    public async Task KernelBootStopAndRestart_ShouldWirePortsGateStartupAndPowerOffRunningSlots()
    {
        var powerPort = new FakeSlotPowerPort();
        var resultSink = new FakeResultSinkPort();
        var checkpointPort = new FakeCheckpointPort();
        var clock = new ManualTimeProvider(BaseTime);

        await using var engine = new KernelEngine();
        engine.RegisterPlugin(() => new AgingApplicationPlugin(
            timeProvider: clock,
            slotCapacity: 16));
        engine.RegisterPlugin(() => new FakeHardwareAdapterPlugin(powerPort, resultSink, checkpointPort));

        await engine.StartAsync();

        var control = engine.Services.ResolveRequired<IAgingControlPort>();
        var ingress = engine.Services.ResolveRequired<IAgingSampleIngressPort>();
        var query = engine.Services.ResolveRequired<IAgingSnapshotQueryPort>();
        Assert.Equal(16, query.SlotCapacity);

        var spec = new AgingSpecification(
            TimeSpan.FromSeconds(60),
            [new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(5))]);

        await control.StartSessionAsync(0, "DUT-PASS", spec);
        await control.StartSessionAsync(1, "DUT-ACTIVE", spec);

        var t1 = clock.Advance(TimeSpan.FromSeconds(10));
        await ingress.IngestSampleAsync(new AgingSamplePoint(0, 0, 5.0, t1));

        clock.Advance(TimeSpan.FromSeconds(50));
        Assert.Equal(AgingState.Passed, await control.PatrolSlotAsync(0));
        Assert.False(powerPort.IsPowered(0));
        Assert.True(powerPort.IsPowered(1));

        // 停机时自动中止工位并封闭新会话入口
        await engine.StopAsync();

        Assert.False(powerPort.IsPowered(1));
        Assert.True(query.TryGetSlotSnapshot(1, out var slot1Snapshot));
        Assert.Equal(AgingState.Aborted, slot1Snapshot.State);
        Assert.Equal(2, resultSink.Results.Count);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            control.StartSessionAsync(2, "DUT-WHILE-STOPPED", spec).AsTask());

        // 内核重启后应重新开放工位上电启动
        await engine.StartAsync();
        await control.StartSessionAsync(2, "DUT-RESTARTED", spec);
        Assert.True(powerPort.IsPowered(2));
    }
}
