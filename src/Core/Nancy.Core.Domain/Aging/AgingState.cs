namespace Nancy.Core.Domain.Aging;

// 被测产品单次老化流程状态
public enum AgingState
{
    // 待开始
    Pending,

    // 老化测试进行中
    Running,

    // 跑满时长且全部测试项达标
    Passed,

    // 超出连续不良时间判定为不良品
    Failed,

    // 人工或外部指令中止
    Aborted
}
