using System.Diagnostics.CodeAnalysis;

namespace Nancy.Core.Domain.Aging;

// 单次老化测试的目标时长与必测项规则规格
public sealed class AgingSpecification
{
    private readonly Dictionary<string, TestItemRule> _ruleMap;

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

        var (map, orderedList) = IndexRules(rules);
        TargetDuration = targetDuration;
        _ruleMap = map;
        Rules = orderedList;
    }

    public TimeSpan TargetDuration { get; }

    public IReadOnlyList<TestItemRule> Rules { get; }

    // 按测试项标识查找对应的判定规则
    public bool TryGetRule(string itemId, [NotNullWhen(true)] out TestItemRule? rule)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            rule = null;
            return false;
        }

        return _ruleMap.TryGetValue(itemId.Trim(), out rule);
    }

    // 索引必测项规则列表并拦截空表或重名项
    private static (Dictionary<string, TestItemRule> Map, IReadOnlyList<TestItemRule> List) IndexRules(
        IEnumerable<TestItemRule> rules)
    {
        var map = new Dictionary<string, TestItemRule>(StringComparer.OrdinalIgnoreCase);
        var list = new List<TestItemRule>();

        foreach (var rule in rules)
        {
            ArgumentNullException.ThrowIfNull(rule, nameof(rules));

            if (!map.TryAdd(rule.ItemId, rule))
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

        return (map, list.AsReadOnly());
    }
}
