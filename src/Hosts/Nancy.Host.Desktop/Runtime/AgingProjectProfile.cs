using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Domain.Aging;
using Nancy.Core.Hardware.Topology;

namespace Nancy.Host.Desktop.Runtime;

// 描述项目测试项、硬件拓扑与模块的画像
public sealed class AgingProjectProfile
{
    private readonly Dictionary<string, string> _unitsByItemId;

    // 封装项目名称、测试规则、单位表、拓扑与模块工厂
    public AgingProjectProfile(
        string projectName,
        IReadOnlyList<TestItemRule> testItems,
        IReadOnlyDictionary<string, string> itemUnits,
        HardwareTopologyTable topology,
        IReadOnlyList<string> modulePluginIds,
        IReadOnlyList<Func<IPlugin>> modulePluginFactories,
        TimeSpan? maxSilenceDuration = null,
        IFaultDrillController? faultDrillController = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectName);
        ArgumentNullException.ThrowIfNull(testItems);
        ArgumentNullException.ThrowIfNull(itemUnits);
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(modulePluginIds);
        ArgumentNullException.ThrowIfNull(modulePluginFactories);

        if (testItems.Count == 0)
        {
            throw new ArgumentException("Project profile requires at least one TestItemRule.", nameof(testItems));
        }

        ProjectName = projectName.Trim();
        TestItems = testItems;
        Topology = topology;
        ModulePluginIds = modulePluginIds;
        ModulePluginFactories = modulePluginFactories;
        MaxSilenceDuration = maxSilenceDuration ?? TimeSpan.FromSeconds(2.5);
        FaultDrillController = faultDrillController;
        _unitsByItemId = new Dictionary<string, string>(itemUnits, StringComparer.OrdinalIgnoreCase);
    }

    public string ProjectName { get; }

    public IReadOnlyList<TestItemRule> TestItems { get; }

    public HardwareTopologyTable Topology { get; }

    public IReadOnlyList<string> ModulePluginIds { get; }

    public IReadOnlyList<Func<IPlugin>> ModulePluginFactories { get; }

    public TimeSpan MaxSilenceDuration { get; }

    public IFaultDrillController? FaultDrillController { get; }

    // 按测试项标识查询当前项目配置的物理量单位
    public string ResolveUnit(string itemId) =>
        _unitsByItemId.TryGetValue(itemId, out var unit) ? unit : string.Empty;

    // 按指定目标时长生成当前项目的老化规格
    public AgingSpecification CreateSpecification(TimeSpan targetDuration) =>
        new(targetDuration, TestItems, MaxSilenceDuration);
}
