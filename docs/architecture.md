# 当前架构说明

## 1. 工程与依赖关系

当前解决方案 `Nancy.Kernel.slnx` 包含 4 个正交核心类库、2 个跨项目通用基础设施插件类库与 4 个测试工程（生产代码保持零第三方 NuGet 包、零 UI、零具体硬件驱动依赖），统一通过 `Directory.Build.props` 锁定 `net10.0`、`C# 14` 与 `Nullable`：

```mermaid
flowchart TD
    Kernel["Nancy.Core.Kernel"] --> Abstractions["Nancy.Core.Abstractions"]
    Application["Nancy.Core.Application"] --> Abstractions
    Application --> Domain["Nancy.Core.Domain"]
    Storage["Nancy.Plugins.Storage"] --> Application
    Storage --> Abstractions
    Scheduler["Nancy.Plugins.Scheduler"] --> Application
    Scheduler --> Abstractions
    PluginsTests["Nancy.Plugins.Tests"] --> Storage
    PluginsTests --> Scheduler
    PluginsTests --> Kernel
    ApplicationTests["Nancy.Core.Application.Tests"] --> Application
    ApplicationTests --> Kernel
    KernelTests["Nancy.Core.Kernel.Tests"] --> Kernel
    DomainTests["Nancy.Core.Domain.Tests"] --> Domain
```

- **`Nancy.Core.Abstractions`**：微内核插件生命周期、运行期主动报障入口、服务注册与事件总线契约及插件状态/故障事件（零外部依赖）。
- **`Nancy.Core.Kernel`**：微内核引擎、可注入时间源与可配置的插件阶段时限保护、按契约声明受限的服务视图与无锁 0GC 事件总线（仅依赖 `Nancy.Core.Abstractions`）。
- **`Nancy.Core.Domain`**：基于单调时钟的老化状态机、软/硬双层保护阈值、传感器断线与通信看门狗隔离、断点续跑时长累加及无异常热路径判定（零外部依赖）。
- **`Nancy.Core.Application`**：老化定长通道预分配、六边形业务输入/输出端口、**零具体实现的纯抽象硬件模块与数据管道契约（`Aging/Hardware/`）**、分闸重试与触点粘连锁死急停、掉电检查点持久化及微内核桥接插件（引用 `Nancy.Core.Domain` 与 `Nancy.Core.Abstractions`）。
- **`Nancy.Plugins.Storage`**：本地物理刷盘双代备份检查点存储与追加式 JSONL 终态结果归档通用插件（引用 `Nancy.Core.Application` 与 `Nancy.Core.Abstractions`）。
- **`Nancy.Plugins.Scheduler`**：基于双 `PeriodicTimer` 的后台看门狗巡检与周期检查点落盘通用调度插件（引用 `Nancy.Core.Application` 与 `Nancy.Core.Abstractions`）。
- **4 个测试工程**：共 190 项测试覆盖微内核契约、工控安全边界、异构模块类型（`ReadOnlySpan<byte>` 字节流与 CAN 帧）抽象管道 0GC 验证及掉电恢复闭环。

## 2. 已落地模块：`Nancy.Core.Abstractions`

- **`Plugins/PluginState` & `PluginStateExtensions`**：9 阶段软件插件状态枚举、15 条合法流转守卫 `CanTransitionTo` 与 `IsTransient` 过渡态判断。
- **`Plugins/PluginDescriptor`**：封装只读的 `Id`、`Name`、`Version` 与四类服务契约声明——`ProvidedServices`（本插件在初始化阶段注册）、`RequiredServices`（必须恰有一个提供方）、`OptionalServices`（至多一个提供方，有则使用）、`CollectedServices`（提供方数量不限，全部取用）；契约去重，并拦截同一契约同时出现在两类声明中。插件之间不引用彼此的 ID，依赖关系完全由契约供需推导；一个契约允许几个提供方由消费方的声明决定，提供方的写法不变。
- **`Plugins/IPluginContext` & `IPlugin`**：暴露受控上下文（`Services`、`EventBus` 及运行期后台故障上报 `ReportFaultAsync`）与支持 `CancellationToken`、`IAsyncDisposable` 的插件生命周期契约。
- **`Services/IServiceRegistry`**：`Register` 为契约追加一个实例（同一契约可有多个）；`TryResolve` 与 `ResolveRequired` 按唯一实例解析，存在多个时抛异常而不任选其一；`ResolveAll` 按注册顺序返回全部实例，无则为空。
- **`Events/IKernelEvent`、`IKernelEventBus`、`PluginStateChanged` & `PluginFaulted`**：带 `OccurredAt` 时间戳的事件契约、异步发布/显式退订总线接口，以及零装箱值类型插件状态变更与异常故障上报事件。

## 3. 已落地模块：`Nancy.Core.Kernel`

- **`Services/ServiceRegistry` & `PluginScopedServiceRegistry`**：线程安全地为每个契约保存多个实例并记录各自归属的插件 ID（宿主直接注册的实例无归属）；插件专属视图只允许注册 `ProvidedServices` 中声明的契约，解析方式必须与声明一致——声明为必需或可选的契约只能按唯一实例解析，声明为集合的契约只能用 `ResolveAll` 解析，未声明即抛异常（无论该契约由谁提供），并在插件转入 `Faulted` 或 `Disposed` 时自动清理其注册的全部实例。视图绑定创建时的插件实例：实例已故障、已销毁或已被重建替换后，其迟到的服务注册被拒绝（与状态切换原子互斥），被替换实例的迟到报障不再生效。
- **`Events/InMemoryKernelEventBus`、`EventBucket` & `EventSubscription`**：按精确事件类型分桶存储只读快照，按订阅顺序串行派发；值类型事件同步完成路径保持 0GC，处理器异常互不阻断并聚合为 `AggregateException`，支持取消短路与 `IDisposable` 幂等退订。
- **`Plugins/PluginContext` & `PluginDependencyResolver`**：封装运行期主动报障回调上下文；解析器由“契约 → 全部提供方”推导插件间的依赖边并做拓扑排序，并在任何插件初始化之前按消费方的声明校验提供方数量（插件提供方与宿主已注册实例合计）：必需契约必须恰有一个，可选契约至多一个，集合契约不限；数量不符时报错指明消费方与全部提供来源。消费方排在其所消费契约的全部插件提供方之后；同时拦截重复 ID 与循环依赖（报错给出一条真实环路）。
- **`Plugins/PluginCatalog`**：线程安全的插件登记表，保存最近一次解析出的拓扑顺序；首次顺序解析通过后才冻结登记，因校验失败而被拒的启动之后仍可补注册插件。
- **`Plugins/PluginRegistration`、`PluginStateCoordinator`、`PluginLifecycleRunner` & `KernelEngine`**：采用 `Func<IPlugin>` 工厂注册，串行管控两阶段启动、带单插件硬超时保护的逆序停机/销毁（防止上层挂死插件阻塞底层硬件断电）、异常逆序回滚与全程 `PluginStateChanged`/`PluginFaulted` 上报。初始化结束时校验插件已注册其声明提供的全部契约，否则该插件转入 `Faulted`。
  - **故障恢复**：`RebuildPluginAsync` 把故障插件连同其全部传递下游（凡已初始化过的）按逆序停止、销毁并用工厂重建至 `Registered`，下游因此不会继续持有已销毁实例的服务；工厂抛错的插件停在 `Disposed`，可再次重建。`StartAsync` 可在内核运行中调用，只拉起尚未运行的插件，失败时也只回滚本次启动的插件，因此恢复单个插件无需全量停机。
  - **运行期故障策略**：插件运行期报障后，内核只隔离该插件、清理其服务并发布 `PluginFaulted`，不自动停止其下游；是否停机或重建由宿主订阅事件后决定。
  - **通知隔离**：订阅方异常或超出通知时限不改变状态流转，操作完成后统一抛给调用方；某类事件的订阅方在一次生命周期操作内超时一次后，`NotificationCircuit` 使该次操作剩余的同类通知直接跳过，订阅方挂起造成的总延迟不随插件数量增长。
  - `KernelEngine` 仅接受内核自有的 `ServiceRegistry` 实例以保证契约声明约束始终生效。
- **`KernelOptions` 与时间源注入**：`KernelEngine` 通过构造函数接受 `TimeProvider`（默认系统时钟），事件 `OccurredAt` 与全部限时均由它驱动；`KernelOptions` 配置三类时限并在构造时校验取值——`PluginStartupTimeout`（初始化与启动各自适用，默认 30 秒，可显式设为无限）、`PluginShutdownTimeout`（停止与销毁各自适用，默认 10 秒，必须有限）、`NotificationTimeout`（单次状态/故障通知，默认 10 秒，必须有限）。任一阶段超时即放弃等待该插件、抛出指明插件与阶段的 `TimeoutException` 并将其转入 `Faulted`。

## 4. 已落地模块：`Nancy.Core.Domain`

- **`Aging/AgingState`、`AgingStateExtensions`、`AgingFaultKind` & `SampleRejectReason`**：定义产品老化 6 阶段状态（`Pending`、`Running`、`Passed`、`Failed`、`DeviceFault`、`Aborted`），区分被测品不良（软限防抖超时 `SoftLimitTimeout`、硬极限 0ms 瞬断 `HardLimitInstantTrip`）与设备链路异常（传感器非法读数 `SensorInvalidReading`、看门狗静默失联 `SampleSilenceTimeout`），并提供无异常拒绝码 `SampleRejectReason`。
- **`Aging/TestItemRule` & `AgingItemStatus`**：定义软防抖区间 `[MinValue, MaxValue]`、安全硬极限 `[HardMinValue, HardMaxValue]` 与 `SampleReadingGrade` 四级判定，以及基于单调耗时的 `AgingItemStatus` 值类型快照。
- **`Aging/AgingSpecification` & `AgingFailureInfo`**：定义目标总时长 `TargetDuration`、可选采样看门狗阈值 `MaxSampleSilenceDuration`、必测项整数索引映射 `TryGetItemIndex` 及单调耗时故障证据快照。
- **`Aging/ItemEvaluationTracker` & `AgingSession`**：全链路采用单调相对耗时 `TimeSpan` 免疫系统日历校时跳变；支持断点续跑历史时长 `PriorAccumulatedDuration` 累加、无异常热路径采样 `TryRecordSample`、主动看门狗与到期巡检 `EvaluatePatrol` 及批量拷贝单项状态 `CopyItemStatuses`。

## 5. 已落地模块：`Nancy.Core.Application`

- **`Aging/Models/` & `Aging/Events/`**：定义 24B 非托管单调时钟采样点 `AgingSamplePoint`、无异常通道状态码 `SampleIngestStatus`、批量统计 `BatchIngestReport`、巡检统计 `PatrolSweepReport`、带故障锁死标记的 `AgingSlotSnapshot`、终态归档 `AgingSessionResult`、掉电检查点 `AgingSlotCheckpoint`，以及值类型状态流转事件 `AgingSessionStateChangedEvent` 与硬件锁死告警事件 `AgingSlotHardwareFaultEvent`。
- **`Aging/Ports/`**：输入端口包含 `IAgingControlPort`、`IAgingSampleIngressPort` 与 `IAgingSnapshotQueryPort`；输出端口包含 `IAgingSlotPowerPort`（上下电与整柜总急停 `EmergencyTripAsync`）、`IAgingResultSinkPort` 与 `IAgingCheckpointPort`（检查点加载、批量保存与完结清理）。
- **`Aging/Hardware/`（纯抽象硬件接入与零分配数据管道契约，零具体实现类）**：
  - `HardwareModuleHealth` & `IHardwareModule`：定义硬件模块健康状态枚举（`Offline`、`Online`、`Degraded`、`Faulted`）与基础模块身份契约（`ModuleId`、`ModuleType`、`Health`）。
  - `LogicalChannelTarget`、`IChannelTopology<TAddress>` & `ISlotPowerTopology<TAddress>`：以泛型 `TAddress` 抽象任意模块类型的内部寻址（不预假设整数通道号），规范“模块地址 -> `(SlotId, ItemIndex)`”采集映射与“逻辑工位 -> 模块地址”供电控制寻址契约。
  - `IFrameDecodeStage<TRawFrame>` & `IAcquisitionPipeline`：利用 C# 14 `where TRawFrame : allows ref struct` 定义零分配原始帧解码契约 `Decode(scoped in TRawFrame, Span<AgingSamplePoint>)`（支持直接解码栈上 `ReadOnlySpan<byte>` 或自定义 `ref struct` 报文），并通过 `IAcquisitionPipeline`（`StartAsync`、`StepOnceAsync`、`StopAsync`）将总线读写仲裁、轮询/推流调度与信号换算完全交由下游具体模块类型实现。
- **`Aging/Services/` & `Aging/Plugins/AgingApplicationPlugin`**：插件声明提供三个输入端口、必需 `IAgingSlotPowerPort`、可选 `IAgingResultSinkPort` 与 `IAgingCheckpointPort`，不关心由哪个插件提供；开机按固定物理容量预分配 `AgingSlotContext[]` 数组；实现 0GC 采样与看门狗巡检、主控与旁路异常单向隔离、分闸重试与触点粘连锁死总急停，以及宿主停机自动断电并保存最新进度检查点。

## 6. 已落地模块：`Nancy.Plugins.Storage`

- **`CheckpointBinaryCodec` & `AtomicFileCheckpointStore`**：实现 `IAgingCheckpointPort`，采用 `"NCHK"` 魔数头、版本号与尾部 64 位 FNV-1a 校验和编码检查点；落盘时先向 `checkpoints.tmp` 写入并执行 `Flush(flushToDisk: true)` 物理同步，再将旧主文件轮转为 `checkpoints.bak` 并原子重命名覆盖 `checkpoints.dat`，主文件半写损坏时自动回退至 `.bak` 备份恢复。
- **`JsonLinesResultSinkStore` & `LocalStoragePlugin`**：复用 `ArrayBufferWriter<byte>` 与 `Utf8JsonWriter` 将终态记录追加同步写入 `aging-results.jsonl`（安全处理 `NaN`/`Infinity` 传感器故障值），并通过 `LocalStoragePlugin`（`nancy.aging.storage.local`）声明提供并向微内核注册 `IAgingCheckpointPort` 与 `IAgingResultSinkPort`。

## 7. 已落地模块：`Nancy.Plugins.Scheduler`

- **`AgingSchedulerOptions` & `AgingSchedulerCycleFaultEvent`**：封装看门狗巡检周期 `PatrolInterval` 与检查点刷盘周期 `CheckpointFlushInterval` 正数校验，以及值类型单拍周期异常告警事件。
- **`AgingSchedulerPlugin`**：通用调度插件（`nancy.aging.scheduler`），声明必需契约 `IAgingControlPort`，启动两条基于 `PeriodicTimer` 的后台循环分别驱动 `PatrolAllSlotsAsync` 与 `FlushCheckpointsAsync`；单轮非致命异常发布 `AgingSchedulerCycleFaultEvent` 保持在线，致命异常调用 `ReportFaultAsync` 上报微内核。
