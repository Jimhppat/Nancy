using System.Diagnostics.CodeAnalysis;

namespace Nancy.Core.Domain.Aging;

// 单次老化测试的目标时长与必测项规则规格
public sealed class AgingSpecification
{
    private readonly Dictionary<string, int> _indexMap;
    private readonly TestItemRule[] _rules;

    // 构建老化规格并校验时长与必测项唯一性
    public AgingSpecification(TimeSpan targetDuration, IEnumerable<TestItemRule> rules)
    {
        if (targetDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(targetDuration),
                "TargetDuration must be greater than zero.");
        }

        ArgumentNullException.ThrowIfNull(rules);

        var (indexMap, orderedRules) = IndexRules(rules);
        TargetDuration = targetDuration;
        _indexMap = indexMap;
        _rules = orderedRules;
        Rules = Array.AsReadOnly(_rules);
    }

    public TimeSpan TargetDuration { get; }

    public IReadOnlyList<TestItemRule> Rules { get; }

    // 按测试项标识解析零分配数组下标
    public bool TryGetItemIndex(string itemId, out int itemIndex)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            itemIndex = -1;
            return false;
        }

        var normalized = NeedsTrim(itemId) ? itemId.Trim() : itemId;
        return _indexMap.TryGetValue(normalized, out itemIndex);
    }

    // 按测试项标识查找对应的判定规则
    public bool TryGetRule(string itemId, [NotNullWhen(true)] out TestItemRule? rule)
    {
        if (TryGetItemIndex(itemId, out var index))
        {
            rule = _rules[index];
            return true;
        }

        rule = null;
        return false;
    }

    // 判断字符串首尾是否存在空白字符以避免分配
    private static bool NeedsTrim(string value) =>
        char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1]);

    // 索引必测项规则列表并拦截空表或重名项
    private static (Dictionary<string, int> Map, TestItemRule[] List) IndexRules(
        IEnumerable<TestItemRule> rules)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var list = new List<TestItemRule>();

        foreach (var rule in rules)
        {
            ArgumentNullException.ThrowIfNull(rule, nameof(rules));

            if (!map.TryAdd(rule.ItemId, list.Count))
            {
                throw new ArgumentException(
                    $"Duplicate test item rule '{rule.ItemId}' is not allowed.",
                    nameof(rules));
            }

            list.Add(rule);
        }

        if (list.Count == 0)
        {
            throw new ArgumentException("At least one test item rule is required.", nameof(rules));
        }

        return (map, [.. list]);
    }
}
