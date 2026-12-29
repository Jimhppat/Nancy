using System.Collections.ObjectModel;
using Nancy.Core.Abstractions.Events;
using Nancy.Core.Application.Aging.Events;
using Nancy.Core.Domain.Aging;
using Nancy.Core.Hardware.Events;
using Nancy.Host.Desktop.Mvvm;
using Nancy.Plugins.Scheduler;

namespace Nancy.Host.Desktop.ViewModels;

// 固定上限工控告警流与事件订阅模型
public sealed class AlarmFeedViewModel : ObservableObject, IDisposable
{
    public const int MaxAlarmCapacity = 200;

    private readonly IUiDispatcher _dispatcher;
    private readonly List<IDisposable> _subscriptions = [];
    private int _disposed;

    // 绑定UI主线程调度器并初始化清空告警命令
    public AlarmFeedViewModel(IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        _dispatcher = dispatcher;
        ClearAlarmsCommand = new RelayCommand(() => Entries.Clear());
    }

    public ObservableCollection<AlarmLogEntry> Entries { get; } = [];

    public RelayCommand ClearAlarmsCommand { get; }

    // 订阅内核状态、硬件管道故障与调度异常事件
    public void AttachEventBus(IKernelEventBus eventBus)
    {
        ArgumentNullException.ThrowIfNull(eventBus);

        _subscriptions.Add(eventBus.Subscribe<AgingSessionStateChangedEvent>((evt, _) =>
            DispatchAsync(
                evt.CurrentState is AgingState.Failed or AgingState.DeviceFault ? "WARN" : "INFO",
                $"CH-{evt.SlotId + 1:D2}",
                $"{evt.ProductId}: {evt.PreviousState} -> {evt.CurrentState}")));

        _subscriptions.Add(eventBus.Subscribe<AgingSlotHardwareFaultEvent>((evt, _) =>
            DispatchAsync(
                "CRIT",
                $"CH-{evt.SlotId + 1:D2}",
                $"触点粘连分闸失败！工位锁死并触发总急停: {evt.Fault.Message}")));

        _subscriptions.Add(eventBus.Subscribe<HardwareModulePollFaultEvent>((evt, _) =>
            DispatchAsync("ERR", evt.ModuleId, $"模块轮询异常已隔离: {evt.Exception.Message}")));

        _subscriptions.Add(eventBus.Subscribe<HardwarePipelineCycleFaultEvent>((evt, _) =>
            DispatchAsync("ERR", "Pipeline", $"采集管道周期异常: {evt.Exception.Message}")));

        _subscriptions.Add(eventBus.Subscribe<AgingSchedulerCycleFaultEvent>((evt, _) =>
            DispatchAsync("ERR", evt.WorkerName, $"调度周期异常: {evt.Exception.Message}")));

        _subscriptions.Add(eventBus.Subscribe<PluginFaulted>((evt, _) =>
            DispatchAsync("CRIT", evt.PluginId, $"插件运行期故障: {evt.Exception.Message}")));
    }

    // 在界面主线程直接追加上位机操作日志记录
    public void AppendHmiLog(string level, string message) =>
        AppendOnUiThread(level, "HMI", message);

    // 显式退订全部微内核事件总线订阅句柄
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var sub in _subscriptions)
        {
            sub.Dispose();
        }

        _subscriptions.Clear();
    }

    // 通过UI调度器将后台线程事件切回主线程写入
    private ValueTask DispatchAsync(string level, string source, string message) =>
        _dispatcher.InvokeAsync(() => AppendOnUiThread(level, source, message));

    // 头部插入最新告警并淘汰超限历史记录
    private void AppendOnUiThread(string level, string source, string message)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var brush = level switch
        {
            "CRIT" or "ERR" => AgingStatusPalette.Critical,
            "WARN" => AgingStatusPalette.Warning,
            _ => AgingStatusPalette.Info
        };

        Entries.Insert(0, new AlarmLogEntry(
            DateTimeOffset.Now.ToString("HH:mm:ss.fff"),
            level,
            source,
            message,
            brush));

        while (Entries.Count > MaxAlarmCapacity)
        {
            Entries.RemoveAt(Entries.Count - 1);
        }
    }
}
