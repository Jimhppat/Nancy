# 开发路线图

本文档记录当前已完成进度，并仅向后规划 1 个紧邻阶段。

## 阶段 1：`Nancy.Core.Abstractions` 微内核契约层（已完成）

- [x] `Plugins/PluginState.cs` & `PluginStateExtensions.cs`：插件状态枚举与合法流转规则
- [x] `Plugins/PluginDescriptor.cs`：插件只读元数据与服务契约供需声明（提供/必需/可选/集合）校验
- [x] `Services/IServiceRegistry.cs`：多实例服务契约注册、唯一解析与全部解析接口
- [x] `Events/IKernelEvent.cs`、`IKernelEventBus.cs`、`PluginStateChanged.cs` & `PluginFaulted.cs`：内核异步事件总线与插件状态/故障上报事件契约
- [x] `Plugins/IPluginContext.cs` & `IPlugin.cs`：带运行期主动报障 `ReportFaultAsync` 的插件上下文与生命周期主契约

## 阶段 2：`Nancy.Core.Kernel` 微内核引擎与单元测试（已完成）

- [x] `Services/ServiceRegistry.cs` & `PluginScopedServiceRegistry`：一个契约可挂多个实例并记录归属，仅允许插件按声明的方式注册与解析契约，并在故障/销毁时自动清理服务
- [x] `Events/InMemoryKernelEventBus.cs`、`EventBucket.cs` & `EventSubscription`：精确类型无锁快照派发、0GC 同步快路径、异常隔离聚合与幂等退订句柄
- [x] `Plugins/PluginContext.cs` & `PluginDependencyResolver`：运行期主动报障上下文，由契约供需推导依赖拓扑，按消费方声明校验提供方数量并拦截循环依赖
- [x] `Plugins/PluginCatalog.cs`：插件登记表与拓扑顺序，首次顺序解析通过后才冻结登记
- [x] `Plugins/PluginRegistration.cs`、`PluginStateCoordinator`、`PluginLifecycleRunner` & `KernelEngine`：工厂注册、两阶段启动、单插件硬超时逆序停机保护、异常回滚、状态/故障事件广播，`RebuildPluginAsync` 级联重建传递下游，运行中补启动未运行插件
- [x] `KernelOptions.cs` 与 `TimeProvider` 注入：启动/停机/通知三类时限可配置，事件时间戳与全部限时由注入时间源驱动
- [x] `Plugins/NotificationCircuit.cs` 与实例绑定上下文：订阅方超时后熔断同类通知，故障/销毁/被替换实例的迟到注册与报障失效
- [x] `Nancy.Core.Kernel.Tests`：170 项单元与集成测试全部通过

## 阶段 3：`Nancy.Core.Domain` 老化测试核心领域层（已完成）

- [x] `Aging/AgingState.cs`、`AgingStateExtensions.cs`、`AgingFaultKind` & `SampleRejectReason`：区分产品不良与传感器/通信设备故障的 6 态流转守卫及无异常拒绝码
- [x] `Aging/TestItemRule.cs`、`AgingItemStatus` & `AgingFailureInfo`：软防抖限 + 硬极限 0ms 瞬断双层阈值、非有限读数传感器故障分级与单调时钟快照
- [x] `Aging/AgingSpecification.cs`：目标总时长、采样失联看门狗阈值、必测项唯一校验与整数索引映射
- [x] `Aging/ItemEvaluationTracker.cs` & `AgingSession.cs`：单调相对耗时计时、断点续跑历史时长累加、无异常热路径采样与看门狗主动巡检聚合根
- [x] `Nancy.Core.Domain.Tests`：7 项覆盖双层阈值、看门狗与断点续跑的领域测试全部通过

## 阶段 4：`Nancy.Core.Application` 六边形端口、纯抽象硬件管道契约与安全编排（已完成）

- [x] `Aging/Models/`、`Aging/Events/` & `Aging/Ports/`：单调时钟采样点、无异常状态码、掉电检查点及六边形业务输入/输出端口
- [x] `Aging/Hardware/`：零具体实现类的纯抽象硬件模块身份契约 `IHardwareModule`、泛型寻址拓扑 `IChannelTopology<TAddress>` / `ISlotPowerTopology<TAddress>`、C# 14 `allows ref struct` 零分配帧解码契约 `IFrameDecodeStage<TRawFrame>` 与自驱动采集管道契约 `IAcquisitionPipeline`
- [x] `Aging/Services/` & `Aging/Plugins/AgingApplicationPlugin.cs`：开机定长工位数组预分配、0GC 采样与巡检引擎、主控与旁路异常单向隔离、断电重试与触点粘连锁死总急停、停机自动断电并保存检查点
- [x] `Nancy.Core.Application.Tests`：10 项覆盖系统校时免疫、触点粘连急停、47h 掉电续跑、异构模块类型（`ReadOnlySpan<byte>` 字节流与 CAN 帧）抽象管道切换及 500 轮 `0 Bytes` 线程分配测试全部通过

## 阶段 5：通用掉电安全存储与后台巡检调度插件（已完成）

- [x] `Nancy.Plugins.Storage`：64 位校验和二进制编码、物理刷盘双代备份原子替换检查点库 `AtomicFileCheckpointStore`、追加写盘归档器 `JsonLinesResultSinkStore` 与 `LocalStoragePlugin`
- [x] `Nancy.Plugins.Scheduler`：基于双 `PeriodicTimer` 的看门狗巡检与检查点周期落盘通用插件 `AgingSchedulerPlugin`，支持单拍异常隔离与运行期致命故障上报
- [x] `Nancy.Plugins.Tests`：3 项覆盖主文件损坏回退 `.bak`、JSONL 非有限值安全归档与定时巡检/跨重启检查点续跑集成测试全部通过（全库共 190 项测试通过）

## 阶段 6：外部插件程序集动态发现与声明式配置装载机制（下一阶段）

- [ ] 为微内核补充按目录隔离扫描加载外部 `IPlugin` 程序集与声明式配置绑定的通用框架机制，使下游项目无需改动框架即可插拔装载各自的具体硬件模块类型插件
