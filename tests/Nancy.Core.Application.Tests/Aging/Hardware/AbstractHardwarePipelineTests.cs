using Nancy.Core.Application.Aging.Hardware;
using Nancy.Core.Application.Aging.Services;
using Nancy.Core.Domain.Aging;
using Nancy.Core.Kernel.Events;

namespace Nancy.Core.Application.Tests.Aging.Hardware;

// 验证抽象管道在异构模块类型下的零分配表现
public sealed class AbstractHardwarePipelineTests
{
    // 验证字节流与CAN两套异构模块切换及零分配
    [Fact]
    public async Task DifferentModuleTypes_ShouldImplementAbstractContractsWithZeroGc()
    {
        // 运行字节流寄存器模块并校验500轮零堆分配
        var regTopo = new RegisterTopology(
            new Dictionary<RegisterAddress, LogicalChannelTarget>
            {
                [new RegisterAddress(1, 0x0100)] = new LogicalChannelTarget(0, 0),
                [new RegisterAddress(1, 0x0101)] = new LogicalChannelTarget(0, 1)
            },
            new Dictionary<int, RegisterAddress>
            {
                [0] = new RegisterAddress(1, 0x0001)
            });

        await using (var rs485Module = new HalfDuplexPacketPipeline(regTopo, TimeProvider.System))
        {
            using var busA = new InMemoryKernelEventBus();
            await using var orcA = new AgingOrchestrator(busA, rs485Module, slotCapacity: 2);

            var specA = new AgingSpecification(
                TimeSpan.FromHours(12),
                [
                    new TestItemRule("Voltage", 4.8, 5.2, TimeSpan.FromSeconds(2)),
                    new TestItemRule("Current", 1.0, 1.5, TimeSpan.FromSeconds(2))
                ]);

            await orcA.StartSessionAsync(0, "PSU-RS485", specA);
            rs485Module.SetWirePacket(0, slave: 1, reg: 0x0100, status: 0, rawCode: 502);
            rs485Module.SetWirePacket(1, slave: 1, reg: 0x0101, status: 0, rawCode: 125);

            for (var warm = 0; warm < 10; warm++)
            {
                await rs485Module.StepOnceAsync(orcA);
            }

            var accepted = 0;
            var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 500; i++)
            {
                var rep = await rs485Module.StepOnceAsync(orcA);
                accepted += rep.AcceptedCount;
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
            Assert.Equal(0, allocated);
            Assert.Equal(1000, accepted);
        }

        // 切换为CAN报文模块类型，框架核心零改动运行
        var canTopo = new SimpleCanTopology(new Dictionary<CanSignalAddress, LogicalChannelTarget>
        {
            [new CanSignalAddress(0x181U, 0)] = new LogicalChannelTarget(1, 0),
            [new CanSignalAddress(0x181U, 2)] = new LogicalChannelTarget(1, 1)
        });

        await using var canModule = new CanModulePipeline(canTopo);
        using var busB = new InMemoryKernelEventBus();
        await using var orcB = new AgingOrchestrator(busB, canModule, slotCapacity: 2);

        var specB = new AgingSpecification(
            TimeSpan.FromMilliseconds(35),
            [
                new TestItemRule("Vcc", 3.1, 3.5, TimeSpan.FromSeconds(1)),
                new TestItemRule("Ibias", 0.3, 0.6, TimeSpan.FromSeconds(1))
            ]);

        await orcB.StartSessionAsync(1, "OPTIC-CAN", specB);
        canModule.ReceiveCanFrame(0x181U, ch0Raw: 3300, ch1Raw: 420, TimeProvider.System.GetTimestamp());
        var canReport = await canModule.StepOnceAsync(orcB);
        Assert.Equal(2, canReport.AcceptedCount);

        await Task.Delay(45);
        Assert.Equal(AgingState.Passed, await orcB.PatrolSlotAsync(1));
    }
}
