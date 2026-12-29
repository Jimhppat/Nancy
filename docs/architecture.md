# 当前架构说明

## 1. 工程与依赖关系

当前解决方案 `Nancy.Kernel.slnx` 包含 4 个核心类库与 3 个测试工程，统一通过根目录 `Directory.Build.props` 锁定 `net10.0`、`C# 14` 与 `Nullable`：

```mermaid
flowchart TD
    Kernel["Nancy.Core.Kernel"] --> Abstractions["Nancy.Core.Abstractions"]
    Application["Nancy.Core.Application"] --> Abstractions
    Application --> Domain["Nancy.Core.Domain"]
    ApplicationTests["Nancy.Core.Application.Tests"] --> Application
    ApplicationTests --> Domain
    ApplicationTests --> Kernel
    ApplicationTests --> Abstractions
    KernelTests["Nancy.Core.Kernel.Tests"] --> Kernel
    KernelTests --> Abstractions
    DomainTests["Nancy.Core.Domain.Tests"] --> Domain
```

- **`Nancy.Core.Abstractions`**：已实现微内核插件生命周期、运行期主动报障入口、服务注册与事件总线契约及插件状态/故障内核事件（零外部依赖）。
- **`Nancy.Core.Kernel`**：已实现微内核引擎、单插件停机硬超时保护、依赖权限隔离服务视图与无锁异步事件总线（仅依赖 `Nancy.Core.Abstractions`）。
- **`Nancy.Core.Domain`**：已实现基于单调时钟的老化状态机、软/硬双层保护阈值、传感器断线与通信看门狗隔离、断点续跑时长累加及无异常热路径判定（零外部依赖）。
- **`Nancy.Core.Application`**：已实现老化测试定长通道预分配、六边形输入/输出端口、分闸重试与触点粘连锁死急停、掉电检查点持久化及微内核桥接插件（引用 `Nancy.Core.Domain` 与 `Nancy.Core.Abstractions`）。
- **`Nancy.Core.Kernel.Tests`、`Nancy.Core.Domain.Tests` & `Nancy.Core.Application.Tests`**：`xUnit` 测试工程，共 134 项测试覆盖微内核契约与停机超时、工控安全保护边界及 0GC 热路径。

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
- **`Aging/Services/`**：`AgingSlotRegistry` 开机按固定物理容量一次性预分配 `AgingSlotContext[]` 数组；`AgingSampleIngressEngine` 与 `AgingPatrolCoordinator` 实现 0GC 采样与巡检（单通道脏数据不中断整批采集）；`AgingHardwareActuator` 保障主控上电与旁路事件异常单向隔离，并在断电重试彻底失败时锁死工位、触发 `EmergencyTripAsync` 总急停；`AgingCheckpointCoordinator` 复用预分配缓冲刷写掉电检查点；`AgingOrchestrator` 统一编排全部用例并支持 `IAsyncDisposable` 安全排空。
- **`Aging/Plugins/AgingApplicationPlugin`**：微内核插件入口，按机台容量装配输入/输出端口，绑定运行态上电门控并在 `StopAsync` 自动中止运行中工位执行断电保护。
