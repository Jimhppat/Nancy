namespace Nancy.Core.Application.Aging.Hardware;

// 模块寻址解析为业务坐标的采集拓扑契约
public interface IChannelTopology<TAddress>
{
    // 将模块内部寻址解析为逻辑工位与测试项坐标
    bool TryResolveTarget(in TAddress moduleAddress, out LogicalChannelTarget target);
}
