# 当前架构说明

## 1. 工程与依赖关系

当前解决方案 `Nancy.Kernel.slnx` 包含 4 个核心类库与 2 个测试工程，统一通过根目录 `Directory.Build.props` 锁定 `net10.0`、`C# 14` 与 `Nullable`：

```mermaid
flowchart TD
    Kernel["Nancy.Core.Kernel"] --> Abstractions["Nancy.Core.Abstractions"]
    Application["Nancy.Core.Application"] --> Abstractions
    Application --> Domain["Nancy.Core.Domain"]
    KernelTests["Nancy.Core.Kernel.Tests"] --> Kernel
    KernelTests --> Abstractions
    DomainTests["Nancy.Core.Domain.Tests"] --> Domain
```

- **`Nancy.Core.Abstractions`**：已实现微内核插件、服务注册与事件总线契约（零外部依赖）。
- **`Nancy.Core.Kernel`**：已实现微内核引擎（仅依赖 `Nancy.Core.Abstractions`）。
- **`Nancy.Core.Domain`**：已实现老化测试核心状态机、连续不良时间防抖与达标结算规则（零外部依赖）。
- **`Nancy.Core.Application`**：当前为空工程，引用 `Nancy.Core.Domain` 与 `Nancy.Core.Abstractions`。
- **`Nancy.Core.Kernel.Tests` & `Nancy.Core.Domain.Tests`**：`xUnit` 测试工程，分别验证微内核机制与老化领域业务规则。

## 2. 已落地模块：`Nancy.Core.Abstractions`

- **`Plugins/PluginState` & `PluginStateExtensions`**：9 阶段软件插件状态枚举、`CanTransitionTo` 流转守卫与 `IsTransient` 过渡态判断。
- **`Plugins/PluginDescriptor`**：封装只读的 `Id`、`Name`、`Version` 与 `Dependencies`（忽略大小写去重及自依赖拦截）。
- **`Plugins/IPluginContext` & `IPlugin`**：暴露受控上下文（`Services` + `EventBus`）及支持 `CancellationToken` 与 `IAsyncDisposable` 的插件生命周期契约。
- **`Services/IServiceRegistry`**：单例契约注册 `Register`、尝试解析 `TryResolve` 与必需依赖解析 `ResolveRequired`。
- **`Events/IKernelEvent` & `IKernelEventBus`**：带 `OccurredAt` 时间戳的事件契约、异步发布 `PublishAsync` 与返回 `IDisposable` 的订阅 `Subscribe`。

## 3. 已落地模块：`Nancy.Core.Kernel`

- **`Services/ServiceRegistry`**：基于 `ConcurrentDictionary` 的线程安全单例服务注册表。
- **`Events/InMemoryKernelEventBus`、`EventBucket`、`EventSubscription`**：按事件类型分桶存储只读快照，无锁异步派发并支持 `IDisposable` 幂等退订。
- **`Plugins/PluginContext`**：组装服务注册表与事件总线提供给插件。
- **`Plugins/PluginDependencyResolver`**：基于入度拓扑排序解析启动顺序，检测重复 ID、缺失依赖与循环依赖。
- **`Plugins/PluginRegistration`、`PluginLifecycleRunner`、`KernelEngine`**：串行管控插件注册冻结、两阶段启动、逆序停机、异常自动逆序回滚及引擎资源销毁。

## 4. 已落地模块：`Nancy.Core.Domain`

- **`Aging/AgingState` & `AgingStateExtensions`**：定义产品老化 5 阶段状态（`Pending`、`Running`、`Passed`、`Failed`、`Aborted`）、流转守卫与 `IsTerminal` 终态锁定。
- **`Aging/TestItemRule` & `TestSample`**：定义单测试项合格区间 `[MinValue, MaxValue]` 与 `MaxContinuousFailureDuration` 连续不良防抖阈值，以及带时间戳的单次采样记录。
- **`Aging/AgingSpecification` & `AgingFailureInfo`**：定义老化目标总时长 `TargetDuration`、必测项规则集合（拦截空规则与重名项）及不良触发证据快照。
- **`Aging/ItemEvaluationTracker` & `AgingSession`**：按采样时间戳追踪单件产品老化过程；防抖期内采样恢复达标自动清零不良计时，持续不良达阈值锁定 `Failed`；仅当满目标时长、全部必测项均有达标记录且当前无未恢复不良波动时方可由 `TryComplete` 结算为 `Passed`。
