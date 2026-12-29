using Nancy.Core.Domain.Aging;
using Nancy.Host.Desktop.Runtime;

namespace Nancy.Host.Desktop.ViewModels;

// 整柜批量启停、断点续跑恢复与急停复位执行器
internal sealed class CabinetBatchOperations
{
    private readonly AgingCabinetRuntime _runtime;
    private readonly AgingSlotCardViewModel[] _slots;
    private readonly AlarmFeedViewModel _alarmFeed;

    // 绑定宿主运行时、定长工位表与告警日志流
    public CabinetBatchOperations(
        AgingCabinetRuntime runtime,
        AgingSlotCardViewModel[] slots,
        AlarmFeedViewModel alarmFeed)
    {
        _runtime = runtime;
        _slots = slots;
        _alarmFeed = alarmFeed;
    }

    // 读取磁盘检查点并按累计时长恢复续跑
    public async Task<int> RecoverPendingCheckpointsAsync(CancellationToken cancellationToken)
    {
        var checkpoints = await _runtime.CheckpointReader.LoadCheckpointsAsync(cancellationToken);
        var spec = AgingCabinetHostOptions.CreateStandardSpecification(_runtime.Options.DefaultTargetDuration);

        foreach (var cp in checkpoints)
        {
            await _runtime.Control.ResumeSessionAsync(cp, spec, cancellationToken);
        }

        _alarmFeed.AppendHmiLog("INFO", $"已从磁盘检查点恢复 {checkpoints.Count} 个工位续跑");
        return checkpoints.Count;
    }

    // 为全部非运行且未锁死工位批量上电启动老化
    public async Task StartAllIdleSlotsAsync(CancellationToken cancellationToken)
    {
        var spec = AgingCabinetHostOptions.CreateStandardSpecification(_runtime.Options.DefaultTargetDuration);
        var started = 0;

        for (var slotId = 0; slotId < _slots.Length; slotId++)
        {
            var card = _slots[slotId];
            if (card.IsFaultLocked || (card.IsConfigured && card.State == AgingState.Running))
            {
                continue;
            }

            await _runtime.Control.StartSessionAsync(slotId, $"BATCH-{slotId + 1:D3}", spec, cancellationToken);
            started++;
        }

        _alarmFeed.AppendHmiLog("INFO", $"批量上电完成，共启动 {started} 个工位");
    }

    // 批量中止整柜运行中工位并隔离单通道故障
    public async Task StopAllRunningSlotsAsync(CancellationToken cancellationToken)
    {
        var stopped = 0;
        for (var slotId = 0; slotId < _slots.Length; slotId++)
        {
            if (!_slots[slotId].IsConfigured || _slots[slotId].State != AgingState.Running)
            {
                continue;
            }

            stopped += await TryAbortSingleSlotAsync(slotId, cancellationToken);
        }

        _alarmFeed.AppendHmiLog("WARN", $"已执行整柜批量断电中止，成功切断 {stopped} 个工位");
    }

    // 人工复位整柜总急停接触器脱扣状态
    public void ResetEmergencyBreaker()
    {
        _runtime.CabinetController.ResetEmergencyTrip();
        _alarmFeed.AppendHmiLog("WARN", "人工复位整柜总接触器，主供电回路已恢复");
    }

    // 隔离单工位分闸异常以防阻断其余工位断电
    private async Task<int> TryAbortSingleSlotAsync(int slotId, CancellationToken cancellationToken)
    {
        try
        {
            await _runtime.Control.AbortSessionAsync(slotId, cancellationToken);
            return 1;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _alarmFeed.AppendHmiLog("CRIT", $"CH-{slotId + 1:D2} 分闸异常: {ex.Message}");
            return 0;
        }
    }
}
