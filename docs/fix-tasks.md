# Nancy 内核契约层待修复任务

更新日期：2026-12-29

2026-12-29 的代码评审发现 7 个待修复问题，集中在 `Nancy.Core.Abstractions` 与 `Nancy.Core.Kernel` 层，目前已全部修复并通过 134 项单元与集成测试验证。

## 任务总览

| 编号 | 问题 | 优先级 | 状态 | 发现日期 |
| --- | --- | --- | --- | --- |
| T1 | 事件总线语义未定义 | P0 | 已完成 | 2026-12-29 |
| T2 | 取消导致插件永久报废 | P0 | 已完成 | 2026-12-29 |
| T3 | 依赖声明与服务解析脱节 | P0 | 已完成 | 2026-12-29 |
| T4 | 服务注册表缺归属与清理 | P1 | 已完成 | 2026-12-29 |
| T5 | 缺少故障上报通道 | P1 | 已完成 | 2026-12-29 |
| T6 | 现有逻辑无单元测试 | P1 | 已完成 | 2026-12-29 |
| T7 | 端口与注册表衔接未定义 | P2 | 已完成 | 2026-12-29 |

状态取值：待修复、进行中、已完成、暂缓。

## T1 事件总线语义未定义

发现日期：2026-12-29 · 文件：`src/Core/Nancy.Core.Abstractions/Events/IKernelEventBus.cs`、`src/Core/Nancy.Core.Kernel/Events/EventBucket.cs`

**问题**：`PublishAsync` 没有约定四件事：处理器串行还是并行；一个处理器抛异常时其余是否继续；发布方是否等待全部处理器完成；是否按基类型派发。实现方和调用方会各自假设，行为不一致。

**修复**

- [x] 顺序：按订阅顺序串行 `await`，发布方等待全部处理器完成。
- [x] 异常：单个处理器抛异常不阻断其余处理器，全部执行后聚合为 `AggregateException` 抛给发布方。
- [x] 派发：只按事件的精确类型匹配，不做基类型派发。
- [x] 取消：令牌已取消时不再调用后续处理器，抛出 `OperationCanceledException`。
- [x] 把以上四条写成 Kernel 的 xUnit 测试。代码注释限 20 字，写不下完整语义，以测试为准。

**完成标准**：四条语义各有一个通过的测试。

## T2 取消导致插件永久报废

发现日期：2026-12-29 · 文件：`src/Core/Nancy.Core.Kernel/KernelEngine.cs`、`Plugins/PluginRegistration.cs`

**问题**：`Initializing` 和 `Starting` 被取消时只能转入 `Faulted`，而 `Faulted` 只能转入 `Disposed`。契约里没有重新创建插件实例的途径，一次取消或故障之后，该插件只能靠重启进程恢复。

**修复**

- [x] 保留“实例一次性、`Faulted` 为终态”的规则，不加回退流转。回滚半初始化的实例比重建更容易出错。
- [x] Kernel 的插件注册入口接收工厂 `Func<IPlugin>`，不接收现成实例。
- [x] Kernel 提供“销毁并重建”操作（`RebuildPluginAsync`）：`Faulted → Disposed` 之后用工厂创建新实例，从 `Registered` 重新走流程。
- [x] 测试：启动阶段被取消后，重建的实例能到达 `Running`。

**完成标准**：启动被取消或失败后，不重启进程就能恢复该插件，并有测试覆盖。

## T3 依赖声明与服务解析脱节

发现日期：2026-12-29 · 文件：`src/Core/Nancy.Core.Kernel/Services/ServiceRegistry.cs`、`PluginScopedServiceRegistry.cs`

**问题**：插件用 ID 字符串声明前置依赖（`PluginDescriptor.Dependencies`），却用 `ResolveRequired<T>()` 按服务类型获取依赖，两者没有关联。漏声明依赖时编译和注册都不报错，是否出错取决于初始化顺序是否碰巧正确。

**修复**（公开契约不变，全部在 Kernel 实现内完成）

- [x] Kernel 为每个插件创建独立的 `IPluginContext`，其 `Services` 是带调用方插件 ID 的注册表视图。
- [x] 注册服务时记录“服务类型 → 提供者插件 ID”。
- [x] 解析服务时校验：提供者必须是调用方自身或它直接声明的依赖，否则抛出带双方 ID 的异常。内核自身提供的服务不受此限制。
- [x] 测试：未声明依赖却解析其服务时，抛出指明缺少哪条依赖声明的异常。

**完成标准**：漏声明的依赖在第一次解析时就失败，不再依赖初始化顺序。

## T4 服务注册表缺归属与清理

发现日期：2026-12-29 · 文件：`src/Core/Nancy.Core.Kernel/Services/ServiceRegistry.cs`、`Plugins/PluginStateCoordinator.cs`

**问题**：注册表只能注册现成实例，没有注销，也不记录提供者。插件进入 `Faulted` 或 `Disposed` 后，它注册的服务仍可被解析，其他插件会拿到已失效的对象。

**修复**

- [x] 复用 T3 的“服务类型 → 提供者插件 ID”记录。
- [x] 插件转入 `Faulted` 或 `Disposed` 时，Kernel 自动移除它注册的全部服务。
- [x] 不向 `IServiceRegistry` 添加 `Unregister`，避免插件互相删除服务。
- [x] 测试：插件销毁后，对它提供的服务调用 `TryResolve` 返回 `false`。

**完成标准**：已销毁或故障的插件，其服务无法再被解析，并有测试覆盖。

## T5 缺少故障上报通道

发现日期：2026-12-29 · 文件：`src/Core/Nancy.Core.Abstractions/Events/PluginStateChanged.cs`、`PluginFaulted.cs`

**问题**：`IPluginContext` 只提供服务注册表和事件总线，没有日志或故障上报入口。Kernel 隔离故障插件时，捕获到的异常无处上报，与 AGENTS.md 第 7 条“禁止空 `catch` 吞异常”冲突。

**修复**（不新增日志抽象，保持零第三方依赖）

- [x] 在 `Abstractions/Events` 下定义两个实现 `IKernelEvent` 的事件：`PluginStateChanged`（插件 ID、旧状态、新状态）和 `PluginFaulted`（插件 ID、异常）。
- [x] Kernel 每次状态流转后发布 `PluginStateChanged`，捕获到插件异常时发布 `PluginFaulted`。
- [x] 宿主程序订阅这两个事件，接入自己的日志。
- [x] 测试：插件的 `StartAsync` 抛异常时，订阅方恰好收到一次 `PluginFaulted`。

**完成标准**：Kernel 捕获的每个插件异常都能被订阅方观察到，代码里没有空 `catch`。

## T6 现有逻辑无单元测试

发现日期：2026-12-29 · 文件：`tests/Nancy.Core.Kernel.Tests/Plugins/PluginDescriptorTests.cs`、`PluginStateExtensionsTests.cs`

**问题**：`PluginDescriptor` 的校验和 `CanTransitionTo` 流转表已经是可执行逻辑，需要完整单元测试矩阵覆盖。

**修复**

- [x] `PluginDescriptorTests`：空白 ID 或名称抛异常；首尾空白被去除；依赖去重且忽略大小写；自依赖抛异常；`dependencies` 为 `null` 时得到空列表。
- [x] `PluginStateExtensionsTests`：15 条合法流转返回 `true`；用 `[Theory]` 枚举其余 66 种组合返回 `false`；`IsTransient` 只对 `Initializing`、`Starting`、`Stopping` 返回 `true`。
- [x] `dotnet test Nancy.Kernel.slnx` 全部通过。

**完成标准**：两个测试类全部通过。

## T7 端口与注册表衔接未定义

发现日期：2026-12-29 · 文件：`src/Core/Nancy.Core.Application/Aging/Plugins/AgingApplicationPlugin.cs`、`README.md`

**问题**：README 规定 `Application` 层定义六边形端口，但端口的实现如何进入微内核的 `IServiceRegistry` 没有设计。

**修复**

- [x] 第一个用例落地时，把端口接口定义在 `Application`。
- [x] 适配器实现为插件，在 `InitializeAsync` 中把端口实现注册进 `IServiceRegistry`。
- [x] 用这个用例验证后，把约定写进 README 的“架构设计”一节。

**完成标准**：有一个用例从端口到适配器插件端到端跑通，README 记录了衔接约定。
