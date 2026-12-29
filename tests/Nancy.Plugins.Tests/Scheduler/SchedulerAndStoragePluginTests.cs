using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Application.Aging.Models;
using Nancy.Core.Application.Aging.Plugins;
using Nancy.Core.Application.Aging.Ports;
using Nancy.Core.Domain.Aging;
using Nancy.Core.Kernel;
using Nancy.Plugins.Scheduler;
using Nancy.Plugins.Storage;

namespace Nancy.Plugins.Tests.Scheduler;

// 存储与定时调度通用插件微内核闭环测试
public sealed class SchedulerAndStoragePluginTests : IDisposable
{
    private readonly string _tempDir;

    // 分配独立临时存储目录
    public SchedulerAndStoragePluginTests()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            "nancy-plugin-tests",
            Guid.NewGuid().ToString("N"));
    }

    // 清理临时存储目录
    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private sealed class MinimalPowerStubPlugin : IPlugin, IAgingSlotPowerPort
    {
        public PluginDescriptor Descriptor { get; } = new(
            "test.power.stub",
            "Minimal Power Stub",
            new Version(1, 0, 0));

        // 注册最小供电控制测试桩端口
        public Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
        {
            context.Services.Register<IAgingSlotPowerPort>(this);
            return Task.CompletedTask;
        }

        // 启动供电测试桩插件
        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        // 停止供电测试桩插件
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        // 释放供电测试桩插件
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        // 模拟闭合工位电源
        public ValueTask PowerOnAsync(int slotId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        // 模拟切断工位电源
        public ValueTask PowerOffAsync(int slotId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        // 模拟触发总急停脱扣
        public ValueTask EmergencyTripAsync(int faultedSlotId, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }

    // 验证调度自动巡检、停机存盘与重启续跑
    [Fact]
    public async Task SchedulerAndStorage_ShouldPatrolSilenceAndPersistCheckpointsAcrossReboot()
    {
        var silenceSpec = new AgingSpecification(
            TimeSpan.FromHours(1),
            [new TestItemRule("V", 4.8, 5.2, TimeSpan.FromSeconds(1))],
            maxSampleSilenceDuration: TimeSpan.FromMilliseconds(50));

        var resumeSpec = new AgingSpecification(
            TimeSpan.FromMilliseconds(120),
            [new TestItemRule("V", 4.8, 5.2, TimeSpan.FromSeconds(1))]);

        await using (var firstBoot = BuildKernel())
        {
            await firstBoot.StartAsync();
            var control = firstBoot.Services.ResolveRequired<IAgingControlPort>();
            var ingress = firstBoot.Services.ResolveRequired<IAgingSampleIngressPort>();
            var query = firstBoot.Services.ResolveRequired<IAgingSnapshotQueryPort>();

            await control.StartSessionAsync(0, "DUT-SILENT", silenceSpec);
            await control.StartSessionAsync(1, "DUT-RESUME", resumeSpec);
            await ingress.IngestSampleAsync(new AgingSamplePoint(1, 0, 5.0, TimeProvider.System.GetTimestamp()));

            var deadline = DateTimeOffset.UtcNow.AddSeconds(2);
            while (DateTimeOffset.UtcNow < deadline &&
                   (!query.TryGetSlotSnapshot(0, out var s0) || !s0.State.IsTerminal()))
            {
                await Task.Delay(20);
            }

            Assert.True(query.TryGetSlotSnapshot(0, out var silentSnap));
            Assert.Equal(AgingState.DeviceFault, silentSnap.State);
        }

        await using var secondBoot = BuildKernel();
        await secondBoot.StartAsync();

        var checkpointPort = secondBoot.Services.ResolveRequired<IAgingCheckpointPort>();
        var control2 = secondBoot.Services.ResolveRequired<IAgingControlPort>();
        var ingress2 = secondBoot.Services.ResolveRequired<IAgingSampleIngressPort>();

        var checkpoints = await checkpointPort.LoadCheckpointsAsync();
        var resumeCp = Assert.Single(checkpoints, c => c.SlotId == 1);
        Assert.Equal("DUT-RESUME", resumeCp.ProductId);

        await control2.ResumeSessionAsync(resumeCp, resumeSpec);
        await Task.Delay(80);
        await ingress2.IngestSampleAsync(new AgingSamplePoint(1, 0, 5.0, TimeProvider.System.GetTimestamp()));

        Assert.Equal(AgingState.Passed, await control2.PatrolSlotAsync(1));
    }

    // 装配本地存储、应用层与高频测试调度插件
    private KernelEngine BuildKernel()
    {
        var engine = new KernelEngine();
        engine.RegisterPlugin(() => new LocalStoragePlugin(_tempDir));
        engine.RegisterPlugin(() => new MinimalPowerStubPlugin());
        engine.RegisterPlugin(() => new AgingApplicationPlugin(
            dependencies: [LocalStoragePlugin.DefaultPluginId, "test.power.stub"],
            slotCapacity: 4));
        engine.RegisterPlugin(() => new AgingSchedulerPlugin(
            new AgingSchedulerOptions(
                TimeSpan.FromMilliseconds(20),
                TimeSpan.FromMilliseconds(25))));
        return engine;
    }
}
