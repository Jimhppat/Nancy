# 当前架构说明

## 1. 工程与依赖关系

当前解决方案 `Nancy.Kernel.slnx` 包含 5 个核心框架类库、3 个外围插件类库、1 个 Avalonia MVVM 桌面宿主程序与 6 个测试工程，统一通过根目录 `Directory.Build.props` 锁定 `net10.0`、`C# 14` 与 `Nullable`：

```mermaid
flowchart TD
    Kernel["Nancy.Core.Kernel"] --> Abstractions["Nancy.Core.Abstractions"]
    Application["Nancy.Core.Application"] --> Abstractions
    Application --> Domain["Nancy.Core.Domain"]
    Hardware["Nancy.Core.Hardware"] --> Application
    Hardware --> Abstractions
    Storage["Nancy.Plugins.Storage"] --> Application
    Storage --> Abstractions
    Scheduler["Nancy.Plugins.Scheduler"] --> Application
    Scheduler --> Abstractions
    Simulation["Nancy.Plugins.Simulation"] --> Hardware
    Simulation --> Abstractions
    HostDesktop["Nancy.Host.Desktop"] --> Kernel
    HostDesktop --> Hardware
    HostDesktop --> Application
    HostDesktop --> Storage
    HostDesktop --> Scheduler
    HostDesktop --> Simulation
    HostDesktopTests["Nancy.Host.Desktop.Tests"] --> HostDesktop
    HardwareTests["Nancy.Core.Hardware.Tests"] --> Hardware
    HardwareTests --> Simulation
    HardwareTests --> Kernel
    PluginsTests["Nancy.Plugins.Tests"] --> Hardware
    PluginsTests --> Storage
    PluginsTests --> Scheduler
    PluginsTests --> Simulation
    PluginsTests --> Kernel
    ApplicationTests["Nancy.Core.Application.Tests"] --> Application
    ApplicationTests --> Kernel
    KernelTests["Nancy.Core.Kernel.Tests"] --> Kernel
    DomainTests["Nancy.Core.Domain.Tests"] --> Domain
```

- **`Nancy.Core.Abstractions`**：已实现微内核插件生命周期、运行期主动报障入口、服务注册与事件总线契约及插件状态/故障内核事件（零外部依赖）。
- **`Nancy.Core.Kernel`**：已实现微内核引擎、单插件停机硬超时保护、依赖权限隔离服务视图与无锁异步事件总线（仅依赖 `Nancy.Core.Abstractions`）。
- **`Nancy.Core.Domain`**：已实现基于单调时钟的老化状态机、软/硬双层保护阈值、传感器断线与通信看门狗隔离、断点续跑时长累加及无异常热路径判定（零外部依赖）。
- **`Nancy.Core.Application`**：已实现老化测试定长通道预分配、六边形输入/输出端口、分闸重试与触点粘连锁死急停、掉电检查点持久化及微内核桥接插件（引用 `Nancy.Core.Domain` 与 `Nancy.Core.Abstractions`）。
- **`Nancy.Core.Hardware`**：已实现硬件模块标准接入契约（轮询/推流采集、开关电、安全急停）、声明式通道拓扑映射与上电前快败校验、预编译 O(1) 零分配采集标定管道及多模块电源路由器（引用 `Nancy.Core.Application` 与 `Nancy.Core.Abstractions`，零具体驱动依赖）。
- **`Nancy.Plugins.Storage`**：已实现本地物理刷盘双代备份检查点存储与追加式 JSONL 终态结果归档插件（引用 `Nancy.Core.Application` 与 `Nancy.Core.Abstractions`）。
- **`Nancy.Plugins.Scheduler`**：已实现基于双 `PeriodicTimer` 的后台看门狗巡检与周期检查点落盘调度插件（引用 `Nancy.Core.Application` 与 `Nancy.Core.Abstractions`）。
- **`Nancy.Plugins.Simulation`**：已实现纯物理通道级虚拟硬件参考模块（轮询 ADC 卡、CAN 推流模块、继电器开关/断路器板），仅引用 `Nancy.Core.Hardware` 与 `Nancy.Core.Abstractions`，与老化业务层彻底解耦。
- **`Nancy.Host.Desktop`**：已实现基于可插拔项目画像 `AgingProjectProfile` 与 Avalonia MVVM 编译绑定的通用老化监控宿主，视图模型完全脱离具体仿真类依赖并按项目规则动态生成通道。
- **6 个测试工程**：共 148 项测试覆盖微内核契约、工控安全边界、拓扑快败与跨项目换模块、推拉双模管道 0GC 热路径、掉电恢复闭环及无头 UI 渲染交互。

## 2. 已落地模块：`Nancy.Core.Abstractions`

- **`Plugins/PluginState` & `PluginStateExtensions`**：9 阶段软件插件状态枚举、15 条合法流转守卫 `CanTransitionTo` 与 `IsTransient` 过渡态判断。
- **`Plugins/PluginDescriptor`**：封装只读的 `Id`、`Name`、`Version` 与 `Dependencies`（忽略大小写去重及自依赖拦截）。
- **`Plugins/IPluginContext` & `IPlugin`**：暴露受控上下文（`Services`、`EventBus` 及运行期后台故障上报 `ReportFaultAsync`）与支持 `CancellationToken`、`IAsyncDisposable` 的插件生命周期契约。
- **`Services/IServiceRegistry`**：单例契约注册 `Register`、尝试解析 `TryResolve` 与必需依赖解析 `ResolveRequired`。
- **`Events/IKernelEvent`、`IKernelEventBus`、`PluginStateChanged` & `PluginFaulted`**：带 `OccurredAt` 时间戳的事件契约、异步发布/显式退订总线接口，以及零装箱值类型插件状态变更与异常故障上报事件。

## 3. 已落地模块：`Nancy.Core.Kernel`

- **`Services/ServiceRegistry` & `PluginScopedServiceRegistry`**：线程安全记录服务归属插件 ID；插件专属视图强制校验调用方只能解析内核公共服务、自身服务或已声明直接依赖的服务，并在插件转入 `Faulted` 或 `Disposed` 时自动清理其注册的全部服务。
- **`Events/InMemoryKernelEventBus`、`EventBucket` & `EventSubscription`**：按精确事件类型分桶存储只读快照，按订阅顺序串行派发；值类型事件同步完成路径保持 0GC，处理器异常互不阻断并聚合为 `AggregateException`，支持取消短路与 `IDisposable` 幂等退订。
- **`Plugins/PluginContext` & `PluginDependencyResolver`**：封装运行期主动报障回调上下文，并基于入度拓扑排序解析启动顺序、检测重复 ID、缺失依赖与循环依赖。
- **`Plugins/PluginRegistration`、`PluginStateCoordinator`、`PluginLifecycleRunner` & `KernelEngine`**：采用 `Func<IPlugin>` 工厂注册，串行管控两阶段启动、带单插件硬超时保护的逆序停机/销毁（防止上层挂死插件阻塞底层硬件断电）、异常逆序回滚、全程 `PluginStateChanged`/`PluginFaulted` 上报，以及通过 `RebuildPluginAsync` 将 `Faulted` 插件销毁并重建至 `Registered`。

## 4. 已落地模块：`Nancy.Core.Domain`

- **`Aging/AgingState`、`AgingStateExtensions`、`AgingFaultKind` & `SampleRejectReason`**：定义产品老化 6 阶段状态（`Pending`、`Running`、`Passed`、`Failed`、`DeviceFault`、`Aborted`），区分被测品不良（软限防抖超时 `SoftLimitTimeout`、硬极限 0ms 瞬断 `HardLimitInstantTrip`）与设备链路异常（传感器非法读数 `SensorInvalidReading`、看门狗静默失联 `SampleSilenceTimeout`），并提供无异常拒绝码 `SampleRejectReason`。
- **`Aging/TestItemRule`、`TestSample` & `AgingItemStatus`**：定义软防抖区间 `[MinValue, MaxValue]`、安全硬极限 `[HardMinValue, HardMaxValue]` 与 `SampleReadingGrade` 四级判定，以及基于单调耗时的 `TestSample` 与 `AgingItemStatus` 值类型快照。
- **`Aging/AgingSpecification` & `AgingFailureInfo`**：定义目标总时长 `TargetDuration`、可选采样看门狗阈值 `MaxSampleSilenceDuration`、必测项整数索引映射 `TryGetItemIndex` 及单调耗时故障证据快照。
- **`Aging/ItemEvaluationTracker` & `AgingSession`**：全链路采用单调相对耗时 `TimeSpan` 免疫系统日历校时跳变；支持断点续跑历史时长 `PriorAccumulatedDuration` 累加、无异常热路径采样 `TryRecordSample`、主动看门狗与到期巡检 `EvaluatePatrol` 及批量拷贝单项状态 `CopyItemStatuses`。

## 5. 已落地模块：`Nancy.Core.Application`

- **`Aging/Models/`**：定义 24B 非托管单调时钟采样点 `AgingSamplePoint`、无异常通道状态码 `SampleIngestStatus`、批量统计 `BatchIngestReport`、巡检统计 `PatrolSweepReport`、带故障锁死标记的 `AgingSlotSnapshot`、终态归档 `AgingSessionResult` 及掉电恢复检查点 `AgingSlotCheckpoint`。
- **`Aging/Events/AgingSessionStateChangedEvent` & `AgingSlotHardwareFaultEvent`**：定义值类型工位状态流转事件与分闸失败硬件锁死告警事件。
- **`Aging/Ports/`**：输入端口包含 `IAgingControlPort`（启动、断点续跑、中止、看门狗巡检、检查点刷盘与故障工位解锁）、`IAgingSampleIngressPort`（单点与批量零分配无异常采样）与 `IAgingSnapshotQueryPort`（定长容量、快照、单项状态与检查点拷贝）；输出端口包含 `IAgingSlotPowerPort`（上下电与整柜总急停 `EmergencyTripAsync`）、`IAgingResultSinkPort` 与 `IAgingCheckpointPort`。
- **`Aging/Services/`**：`AgingSlotRegistry` 开机按固定物理容量一次性预分配 `AgingSlotContext[]` 数组；`AgingSampleIngressEngine` 与 `AgingPatrolCoordinator` 实现 0GC 采样与巡检（单通道脏数据不中断整批采集）；`AgingHardwareActuator` 保障主控上电与旁路事件异常单向隔离，在断电重试彻底失败时锁死工位并触发 `EmergencyTripAsync` 总急停，且在系统停机或设备故障断电时保留最新检查点；`AgingCheckpointCoordinator` 复用预分配缓冲刷写掉电检查点；`AgingOrchestrator` 统一编排全部用例并支持 `IAsyncDisposable` 安全排空。
- **`Aging/Plugins/AgingApplicationPlugin`**：微内核插件入口（`nancy.aging.application`），按机台容量装配输入/输出端口，绑定运行态上电门控，并在 `StopAsync` 封闭新入口、切断运行中工位电源同时通过 `SuspendRunningForShutdownAsync` 保存最新检查点。

## 6. 已落地模块：`Nancy.Core.Hardware`

- **`Modules/`**：定义硬件模块能力 `HardwareModuleCapabilities`、健康度 `HardwareModuleHealth`、元数据 `HardwareModuleDescriptor`、24B 原始采样结构 `RawChannelSample` 与信号质量 `RawChannelQuality`（`Good`、`SensorOpenOrFault`、`ChannelSilent`），以及四大标准模块契约：`IPolledAcquisitionModule`（主动轮询拉取）、`IPushedAcquisitionModule` + `IHardwareSampleSink`（主动推流上报）、`IPowerSwitchModule`（物理通道开关电）与 `IEmergencyBreakerModule`（安全断路器脱扣）。
- **`Registry/IHardwareModuleRegistry` & `HardwareModuleRegistry`**：线程安全登记项目装载的所有硬件模块并分配热路径零哈希查找的整数 `moduleHandle`。
- **`Topology/`**：`LinearSignalScale`（`FusedMultiplyAdd` 线性标定 `Gain/Offset`）、`SampleChannelBinding`、`SlotPowerBinding`、`EmergencyBreakerBinding` 与 `HardwareTopologyTable`，在开机上电前对照注册表执行缺失模块、能力不匹配、重复工位与物理通道越界的快速失败校验 `ValidateAgainstRegistry`。
- **`Pipeline/` & `Events/`**：`CompiledAcquisitionPlan` 开机将拓扑预编译为 `[moduleHandle][physicalChannel]` 定长数组；`RawPushRingBuffer` 提供定长预分配 0GC 推流环形缓冲；`RawSignalConditioner` 与 `HardwareAcquisitionPipeline` 执行零分配轮询 + 推流汇聚、质量码映射（开路转 `NaN`、静默不产点交由看门狗处理）、线性标定与单模块异常隔离（发布 `HardwareModulePollFaultEvent`）；`HardwarePowerRouter` 实现多开关模块与多分区断路器的 `IAgingSlotPowerPort` 路由。
- **`Plugins/`**：`HardwareRegistryPlugin`（`nancy.hardware.registry`）、`HardwareInfrastructurePlugin`（`nancy.hardware.infrastructure`）与 `HardwarePipelinePlugin`（`nancy.hardware.pipeline`）构成严格有向无环拓扑，保障逆序停机时采集管道先停、应用层断电收尾、物理模块最后卸载。

## 7. 已落地模块：`Nancy.Plugins.Storage`

- **`IAgingCheckpointReaderPort`**：提供冷启动加载有效磁盘掉电检查点列表的只读端口 `LoadCheckpointsAsync`。
- **`CheckpointBinaryCodec` & `AtomicFileCheckpointStore`**：采用 `"NCHK"` 魔数头、版本号与尾部 64 位 FNV-1a 校验和编码检查点；落盘时先向 `checkpoints.tmp` 写入并执行 `Flush(flushToDisk: true)` 物理同步，再将旧主文件轮转为 `checkpoints.bak` 并原子重命名覆盖 `checkpoints.dat`，主文件半写损坏时自动回退至 `.bak` 备份恢复。
- **`JsonLinesResultSinkStore`**：实现 `IAgingResultSinkPort`，复用 `ArrayBufferWriter<byte>` 与 `Utf8JsonWriter` 将终态记录追加写入 `aging-results.jsonl` 并物理同步落盘，对 `NaN`/`Infinity` 传感器故障值进行安全哨兵转换。
- **`LocalStoragePlugin`**：被驱动存储插件（`nancy.aging.storage.local`），初始化时预热磁盘检查点并注册 `IAgingCheckpointPort`、`IAgingCheckpointReaderPort` 与 `IAgingResultSinkPort`。

## 8. 已落地模块：`Nancy.Plugins.Scheduler`

- **`AgingSchedulerOptions` & `AgingSchedulerCycleFaultEvent`**：封装看门狗巡检周期 `PatrolInterval` 与检查点刷盘周期 `CheckpointFlushInterval` 正数校验，以及值类型单拍周期异常告警事件。
- **`AgingSchedulerPlugin`**：驱动调度插件（`nancy.aging.scheduler`），声明依赖 `nancy.aging.application`，启动两条基于 `PeriodicTimer` 的后台循环分别调用 `PatrolAllSlotsAsync` 与 `FlushCheckpointsAsync`；单轮非致命异常发布 `AgingSchedulerCycleFaultEvent` 保持在线，对象已销毁或循环致命异常调用 `ReportFaultAsync` 上报微内核。

## 9. 已落地模块：`Nancy.Plugins.Simulation`

- **`SimulatedRelayPowerModule`、`SimulatedPolledAdcModule` & `SimulatedPushedTelemetryModule`**：完全脱离业务工位与老化规格概念，仅面向物理通道索引实现 `Nancy.Core.Hardware` 标准契约，支持原始整型码值三角波纹波、物理通道覆写、信号质量故障、模块离线与触点粘连分闸失败模拟。
- **`SimulatedHardwareModulePlugin`**：将任意组合的虚拟硬件模块实例登记至 `IHardwareModuleRegistry`（`nancy.hardware.modules.simulated`）。

## 10. 已落地模块：`Nancy.Host.Desktop`

- **`Mvvm/ObservableObject`、`RelayCommand`、`AsyncRelayCommand`、`IUiDispatcher` & `AvaloniaUiDispatcher`**：零额外第三方包的轻量 MVVM 基础设施，跨线程事件统一经由 `Dispatcher.UIThread` 派发。
- **`Runtime/AgingProjectProfile`、`DefaultSimulatedProfileFactory`、`IFaultDrillController`、`SimulatedTopologyDrillAdapter`、`AgingCabinetHostOptions`、`AgingCabinetRuntime` & `DesktopHostLifetimeCoordinator`**：通过 `AgingProjectProfile` 声明项目测试项、单位表、硬件拓扑表与模块插件工厂，宿主运行时按画像动态装配微内核与 0GC 采集管道；默认提供双分区多继电器板 + 多原始码值 ADC 卡的示例画像。
- **`ViewModels/` & `Views/`**：视图模型零 `Nancy.Plugins.Simulation` 耦合，按项目画像动态预分配任意数量测试项通道行与定长工位矩阵，非仿真项目自动隐藏演练面板；全部 AXAML 声明 `x:DataType` 编译绑定，`*.axaml.cs` 保持零业务逻辑。
