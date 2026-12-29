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

- **`Nancy.Core.Abstractions`**：已实现微内核插件生命周期、服务注册与事件总线契约及插件状态/故障内核事件（零外部依赖）。
- **`Nancy.Core.Kernel`**：已实现微内核引擎、依赖权限隔离服务视图与无锁异步事件总线（仅依赖 `Nancy.Core.Abstractions`）。
- **`Nancy.Core.Domain`**：已实现老化测试核心状态机、索引化防抖追踪、采样时间水位线、只读状态快照与达标结算规则（零外部依赖）。
- **`Nancy.Core.Application`**：已实现老化测试六边形输入/输出端口、零堆分配数据模型、状态流转内核事件、用例编排器及微内核桥接插件（引用 `Nancy.Core.Domain` 与 `Nancy.Core.Abstractions`）。
- **`Nancy.Core.Kernel.Tests`、`Nancy.Core.Domain.Tests` & `Nancy.Core.Application.Tests`**：`xUnit` 测试工程，共 134 项测试覆盖微内核契约矩阵与故障恢复、老化领域规则及六边形端口 0GC 热路径。

## 2. 已落地模块：`Nancy.Core.Abstractions`

- **`Plugins/PluginState` & `PluginStateExtensions`**：9 阶段软件插件状态枚举、15 条合法流转守卫 `CanTransitionTo` 与 `IsTransient` 过渡态判断。
- **`Plugins/PluginDescriptor`**：封装只读的 `Id`、`Name`、`Version` 与 `Dependencies`（忽略大小写去重及自依赖拦截）。
- **`Plugins/IPluginContext` & `IPlugin`**：暴露受控上下文（`Services` + `EventBus`）及支持 `CancellationToken` 与 `IAsyncDisposable` 的插件生命周期契约。
- **`Services/IServiceRegistry`**：单例契约注册 `Register`、尝试解析 `TryResolve` 与必需依赖解析 `ResolveRequired`。
- **`Events/IKernelEvent`、`IKernelEventBus`、`PluginStateChanged` & `PluginFaulted`**：带 `OccurredAt` 时间戳的事件契约、异步发布/显式退订总线接口，以及零装箱值类型插件状态变更与异常故障上报事件。

## 3. 已落地模块：`Nancy.Core.Kernel`

- **`Services/ServiceRegistry` & `PluginScopedServiceRegistry`**：线程安全记录服务归属插件 ID；插件专属视图强制校验调用方只能解析内核公共服务、自身服务或已声明直接依赖的服务，并在插件转入 `Faulted` 或 `Disposed` 时自动清理其注册的全部服务。
- **`Events/InMemoryKernelEventBus`、`EventBucket` & `EventSubscription`**：按精确事件类型分桶存储只读快照，按订阅顺序串行派发；值类型事件同步完成路径保持 0GC，处理器异常互不阻断并聚合为 `AggregateException`，支持取消短路与 `IDisposable` 幂等退订。
- **`Plugins/PluginContext` & `PluginDependencyResolver`**：组装插件受限上下文，并基于入度拓扑排序解析启动顺序、检测重复 ID、缺失依赖与循环依赖。
- **`Plugins/PluginRegistration`、`PluginStateCoordinator`、`PluginLifecycleRunner` & `KernelEngine`**：采用 `Func<IPlugin>` 工厂注册，串行管控两阶段启动、逆序停机、异常自动逆序回滚、全程 `PluginStateChanged`/`PluginFaulted` 上报，以及通过 `RebuildPluginAsync` 将 `Faulted` 插件销毁并重建恢复至 `Registered`。

## 4. 已落地模块：`Nancy.Core.Domain`

- **`Aging/AgingState` & `AgingStateExtensions`**：定义产品老化 5 阶段状态（`Pending`、`Running`、`Passed`、`Failed`、`Aborted`）、流转守卫与 `IsTerminal` 终态锁定。
- **`Aging/TestItemRule`、`TestSample` & `AgingItemStatus`**：定义单测试项合格区间 `[MinValue, MaxValue]` 与 `MaxContinuousFailureDuration` 防抖阈值，以及值类型采样记录 `TestSample` 和测试项只读快照 `AgingItemStatus`。
- **`Aging/AgingSpecification` & `AgingFailureInfo`**：定义老化目标总时长 `TargetDuration`、必测项规则与整数索引映射 `TryGetItemIndex`（拦截空规则与重名项）及不良触发证据快照。
- **`Aging/ItemEvaluationTracker` & `AgingSession`**：基于连续数组追踪各测试项状态、增量达标/不良计数与全局 `LastSampledAt` 水位线；支持按名称或整数索引零分配录入采样、批量拷贝单项状态 `CopyItemStatuses`，防抖恢复自动清零计时，达阈值锁定 `Failed`，满目标时长且全项达标无活跃不良时由 `TryComplete` 结算为 `Passed`。

## 5. 已落地模块：`Nancy.Core.Application`

- **`Aging/Models/AgingSamplePoint`、`AgingSlotSnapshot` & `AgingSessionResult`**：分别定义高频采集零分配采样点值对象、监控轮询工位快照值对象及终态结算归档值对象。
- **`Aging/Events/AgingSessionStateChangedEvent`**：实现 `IKernelEvent` 的值类型工位状态流转事件。
- **`Aging/Ports/IAgingControlPort`、`IAgingSampleIngressPort` & `IAgingSnapshotQueryPort`**：六边形输入端口，分离会话启停/结算控制、单点/批量零分配采样输入及基于 `Span` 的工位/测试项快照查询。
- **`Aging/Ports/IAgingSlotPowerPort` & `IAgingResultSinkPort`**：六边形输出端口，定义工位上下电硬件控制与终态结果归档契约。
- **`Aging/Services/AgingSlotContext`、`AgingSlotRegistry`、`AgingTransitionExecutor` & `AgingOrchestrator`**：结合轻量同步锁与异步生命周期信号量编排老化用例；正常运行期采样、到期扫描与快照拷贝保持 0GC，兼容硬件采集与宿主机时钟偏斜，支持 `IAsyncDisposable` 安全排空在途硬件操作，状态跃迁时保障故障断电、结果归档与内核事件广播一致执行。
- **`Aging/Plugins/AgingApplicationPlugin`**：微内核插件入口，`InitializeAsync` 解析输出端口并注册三大输入端口，`StartAsync` 开放新会话上电，`StopAsync` 封闭入口并自动中止运行中工位执行断电保护。
