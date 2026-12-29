namespace Nancy.Core.Domain.Aging;

// 热路径无异常采样拒绝原因枚举
public enum SampleRejectReason
{
    // 采样有效并已被接受
    None,

    // 会话未处于运行状态
    NotRunning,

    // 测试项索引越界
    InvalidItemIndex,

    // 单调采样时间戳早于零点或发生回退
    TimestampRegression
}
