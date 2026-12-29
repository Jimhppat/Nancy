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

- **`Nancy.Core.Abstractions`**：已实现微内核插件、服务注册与事件总线契约（零外部依赖）。
- **`Nancy.Core.Kernel`**：已实现微内核引擎（仅依赖 `Nancy.Core.Abstractions`）。
- **`Nancy.Core.Domain`**：已实现老化测试核心状态机、索引化防抖追踪、只读状态快照与达标结算规则（零外部依赖）。
- **`Nancy.Core.Application`**：已实现老化测试六边形输入/输出端口、零堆分配数据模型、状态流转内核事件、用例编排器及微内核桥接插件（引用 `Nancy.Core.Domain` 与 `Nancy.Core.Abstractions`）。
- **`Nancy.Core.Kernel.Tests`、`Nancy.Core.Domain.Tests` & `Nancy.Core.Application.Tests`**：`xUnit` 测试工程，分别验证微内核机制、老化领域业务规则以及六边形端口编排与 0GC 热路径。

## 2. 已落地模块：`Nancy.Core.Abstractions`

- **`Plugins/PluginState` & `PluginStateExtensions`**：9 阶段软件插件状态枚举、`CanTransitionTo` 流转守卫与 `IsTransient` 过渡态判断。
- **`Plugins/PluginDescriptor`**：封装只读的 `Id`、`Name`、`Version` 与 `Dependencies`（忽略大小写去重及自依赖拦截）。
- **`Plugins/IPluginContext` & `IPlugin`**：暴露受控上下文（`Services` + `EventBus`）及支持 `CancellationToken` 与 `IAsyncDisposable` 的插件生命周期契约。
- **`Services/IServiceRegistry`**：单例契约注册 `Register`、尝试解析 `TryResolve` 与必需依赖解析 `ResolveRequired`。
- **`Events/IKernelEvent` & `IKernelEventBus`**：带 `OccurredAt` 时间戳的事件契约、异步发布 `PublishAsync` 与返回 `IDisposable` 的订阅 `Subscribe`。

## 3. 已落地模块：`Nancy.Core.Kernel`

- **`Services/ServiceRegistry`**：基于 `ConcurrentDictionary` 的线程安全单例服务注册表。
- **`Events/InMemoryKernelEventBus`、`EventBucket`、`EventSubscription`**：按事件类型分桶存储只读快照，对值类型事件免装箱并提供同步完成零状态机分配快路径，支持 `IDisposable` 幂等退订。
- **`Plugins/PluginContext`**：组装服务注册表与事件总线提供给插件。
- **`Plugins/PluginDependencyResolver`**：基于入度拓扑排序解析启动顺序，检测重复 ID、缺失依赖与循环依赖。
- **`Plugins/PluginRegistration`、`PluginLifecycleRunner`、`KernelEngine`**：串行管控插件注册冻结、两阶段启动、逆序停机、异常自动逆序回滚及引擎资源销毁。

## 4. 已落地模块：`Nancy.Core.Domain`

- **`Aging/AgingState` & `AgingStateExtensions`**：定义产品老化 5 阶段状态（`Pending`、`Running`、`Passed`、`Failed`、`Aborted`）、流转守卫与 `IsTerminal` 终态锁定。
- **`Aging/TestItemRule`、`TestSample` & `AgingItemStatus`**：定义单测试项合格区间 `[MinValue, MaxValue]` 与 `MaxContinuousFailureDuration` 防抖阈值，以及值类型采样记录 `TestSample` 和测试项只读快照 `AgingItemStatus`。
- **`Aging/AgingSpecification` & `AgingFailureInfo`**：定义老化目标总时长 `TargetDuration`、必测项规则与整数索引映射 `TryGetItemIndex`（拦截空规则与重名项）及不良触发证据快照。
- **`Aging/ItemEvaluationTracker` & `AgingSession`**：基于连续数组追踪各测试项状态与增量达标/不良计数；支持按名称或整数索引零分配录入采样、批量拷贝单项状态 `CopyItemStatuses`，防抖恢复自动清零计时，达阈值锁定 `Failed`，满目标时长且全项达标无活跃不良时由 `TryComplete` 结算为 `Passed`。

## 5. 已落地模块：`Nancy.Core.Application`

- **`Aging/Models/AgingSamplePoint`、`AgingSlotSnapshot` & `AgingSessionResult`**：分别定义高频采集零分配采样点值对象、监控轮询工位快照值对象及终态结算归档值对象。
- **`Aging/Events/AgingSessionStateChangedEvent`**：实现 `IKernelEvent` 的值类型工位状态流转事件。
- **`Aging/Ports/IAgingControlPort`、`IAgingSampleIngressPort` & `IAgingSnapshotQueryPort`**：六边形输入端口，分离会话启停/结算控制、单点/批量零分配采样输入及基于 `Span` 的工位/测试项快照查询。
- **`Aging/Ports/IAgingSlotPowerPort` & `IAgingResultSinkPort`**：六边形输出端口，定义工位上下电硬件控制与终态结果归档契约。
- **`Aging/Services/AgingSlotContext`、`AgingSlotRegistry`、`AgingTransitionExecutor` & `AgingOrchestrator`**：结合轻量同步锁与生命周期门控信号量编排老化用例；正常运行期采样、到期扫描与快照拷贝保持 0GC，状态跃迁时保障故障断电、结果归档与内核事件广播一致执行。
- **`Aging/Plugins/AgingApplicationPlugin`**：微内核插件入口，在 `InitializeAsync` 解析输出端口并注册三大输入端口，在 `StopAsync` 自动中止运行中工位并执行断电保护。
