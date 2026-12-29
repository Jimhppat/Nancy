using Nancy.Core.Domain.Aging;
using Nancy.Core.Hardware;
using Nancy.Plugins.Simulation;

namespace Nancy.Host.Desktop.Runtime;

// 构建多板卡分区默认虚拟老化柜项目画像工厂
public static class DefaultSimulatedProfileFactory
{
    private const int SlotsPerBoard = 8;
    private const int ItemsPerSlot = 3;

    // 按容量创建多块虚拟采集开关板与拓扑画像
    public static AgingProjectProfile Create(int slotCapacity = 16)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotCapacity);

        var zoneCount = (slotCapacity + SlotsPerBoard - 1) / SlotsPerBoard;
        var boards = new List<SimulatedIoBoard>(zoneCount + 1);
        var powerBindings = new List<SimulatedPowerBinding>(slotCapacity);
        var inputBindings = new List<SimulatedInputBinding>(slotCapacity * ItemsPerSlot);

        for (var boardIdx = 0; boardIdx < zoneCount; boardIdx++)
        {
            var board = new SimulatedIoBoard(
                $"sim.board.zone{boardIdx + 1}",
                inputChannelCount: SlotsPerBoard * ItemsPerSlot,
                outputChannelCount: SlotsPerBoard);
            boards.Add(board);
            ConfigureBoardZone(boardIdx, slotCapacity, board, powerBindings, inputBindings);
        }

        var breakerBoardIdx = boards.Count;
        boards.Add(new SimulatedIoBoard("sim.breaker.main", inputChannelCount: 0, outputChannelCount: 1));
        var breakerAddr = new SimulatedChannelAddress(breakerBoardIdx, 0);

        var topology = new SimulatedBoardTopology(
            slotCapacity,
            boards,
            breakerAddr,
            powerBindings,
            inputBindings);

        var drillAdapter = new SimulatedTopologyDrillAdapter(boards, topology, inputBindings);

        return new AgingProjectProfile(
            projectName: "NANCY 工业老化框架 (默认多板卡虚拟画像)",
            slotCapacity: slotCapacity,
            testItems: CreateDefaultRules(),
            itemUnits: new Dictionary<string, string>
            {
                ["Voltage"] = "V",
                ["Current"] = "A",
                ["Temperature"] = "°C"
            },
            powerProviderPluginIds: [SimulatedPowerPlugin.DefaultPluginId],
            hardwarePluginBuilder: (pollInterval, clock) =>
            [
                () => new SimulatedPowerPlugin(boards, topology),
                () => new SimulatedAcquisitionPlugin(
                    new SimulatedAcquisitionPipeline(boards, topology, pollInterval, clock))
            ],
            maxSilenceDuration: TimeSpan.FromSeconds(2.5),
            faultDrillController: drillAdapter);
    }

    // 为单块虚拟板卡配置工位开关与信号绑定
    private static void ConfigureBoardZone(
        int boardIndex,
        int slotCapacity,
        SimulatedIoBoard board,
        List<SimulatedPowerBinding> powerBindings,
        List<SimulatedInputBinding> inputBindings)
    {
        var baseSlot = boardIndex * SlotsPerBoard;
        var count = Math.Min(SlotsPerBoard, slotCapacity - baseSlot);

        for (var local = 0; local < count; local++)
        {
            var slotId = baseSlot + local;
            powerBindings.Add(new SimulatedPowerBinding(
                slotId,
                new SimulatedChannelAddress(boardIndex, local)));

            var chV = local * ItemsPerSlot;
            var chI = chV + 1;
            var chT = chV + 2;

            board.ConfigureInput(chV, nominalRaw: 5000.0, rippleRaw: 40.0);
            board.ConfigureInput(chI, nominalRaw: 1150.0, rippleRaw: 50.0);
            board.ConfigureInput(chT, nominalRaw: 450.0, rippleRaw: 12.0);

            inputBindings.Add(new SimulatedInputBinding(
                new SimulatedChannelAddress(boardIndex, chV),
                new LogicalChannelTarget(slotId, 0),
                ScaleFactor: 0.001));
            inputBindings.Add(new SimulatedInputBinding(
                new SimulatedChannelAddress(boardIndex, chI),
                new LogicalChannelTarget(slotId, 1),
                ScaleFactor: 0.001));
            inputBindings.Add(new SimulatedInputBinding(
                new SimulatedChannelAddress(boardIndex, chT),
                new LogicalChannelTarget(slotId, 2),
                ScaleFactor: 0.1));
        }
    }

    // 创建示例画像电压、电流与温度双层规则
    private static TestItemRule[] CreateDefaultRules() =>
    [
        new("Voltage", 4.75, 5.25, TimeSpan.FromSeconds(1.5), 4.20, 5.80),
        new("Current", 0.80, 1.50, TimeSpan.FromSeconds(1.5), 0.10, 2.50),
        new("Temperature", 20.0, 75.0, TimeSpan.FromSeconds(2.0), 0.0, 95.0)
    ];
}
