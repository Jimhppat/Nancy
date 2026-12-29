using Avalonia.Media;

namespace Nancy.Host.Desktop.ViewModels;

// 固定上限告警与状态事件流只读日志条目
public sealed record AlarmLogEntry(
    string TimestampText,
    string Level,
    string Source,
    string Message,
    IBrush LevelBrush);
