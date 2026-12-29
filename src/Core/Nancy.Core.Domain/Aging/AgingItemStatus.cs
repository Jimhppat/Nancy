namespace Nancy.Core.Domain.Aging;

// 单测试项最新采样与防抖状态只读快照
public readonly record struct AgingItemStatus(
    int ItemIndex,
    string ItemId,
    double? LastValue,
    DateTimeOffset? LastSampledAt,
    bool HasPassedSample,
    bool HasActiveFailure,
    DateTimeOffset? ActiveFailureStartedAt);
