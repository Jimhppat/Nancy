using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Domain.Aging;

namespace Nancy.Host.Desktop.Runtime;

// 描述项目测试规则与模块插件工厂的画像
public sealed class AgingProjectProfile
{
    private readonly Dictionary<string, string> _unitsByItemId;

    // 封装项目名称、容量、测试规则与插件工厂
    public AgingProjectProfile(
        string projectName,
        int slotCapacity,
        IReadOnlyList<TestItemRule> testItems,
        IReadOnlyDictionary<string, string> itemUnits,
        IReadOnlyList<string> powerProviderPluginIds,
        Func<TimeSpan?, TimeProvider, IReadOnlyList<Func<IPlugin>>> hardwarePluginBuilder,
        TimeSpan? maxSilenceDuration = null,
        IFaultDrillController? faultDrillController = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotCapacity);
        ArgumentNullException.ThrowIfNull(testItems);
        ArgumentNullException.ThrowIfNull(itemUnits);
        ArgumentNullException.ThrowIfNull(powerProviderPluginIds);
        ArgumentNullException.ThrowIfNull(hardwarePluginBuilder);

        if (testItems.Count == 0)
        {
            throw new ArgumentException("At least one TestItemRule is required.", nameof(testItems));
        }

        ProjectName = projectName.Trim();
        SlotCapacity = slotCapacity;
        TestItems = testItems;
        PowerProviderPluginIds = powerProviderPluginIds;
        HardwarePluginBuilder = hardwarePluginBuilder;
        MaxSilenceDuration = maxSilenceDuration ?? TimeSpan.FromSeconds(2.5);
        FaultDrillController = faultDrillController;
        _unitsByItemId = new Dictionary<string, string>(itemUnits, StringComparer.OrdinalIgnoreCase);
    }

    public string ProjectName { get; }

    public int SlotCapacity { get; }

    public IReadOnlyList<TestItemRule> TestItems { get; }

    public IReadOnlyList<string> PowerProviderPluginIds { get; }

    public Func<TimeSpan?, TimeProvider, IReadOnlyList<Func<IPlugin>>> HardwarePluginBuilder { get; }

    public TimeSpan MaxSilenceDuration { get; }

    public IFaultDrillController? FaultDrillController { get; }

    // 按测试项标识查询当前项目配置的物理量单位
    public string ResolveUnit(string itemId) =>
        _unitsByItemId.TryGetValue(itemId, out var unit) ? unit : string.Empty;

    // 按指定目标时长生成当前项目的老化规格
    public AgingSpecification CreateSpecification(TimeSpan targetDuration) =>
        new(targetDuration, TestItems, MaxSilenceDuration);
}
