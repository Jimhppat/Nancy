# Nancy 内核契约层待修复任务

更新日期：2026-12-29

2026-12-29 的代码评审发现 7 个待修复问题，集中在 `Nancy.Core.Abstractions` 契约层。T1–T3 要在实现 `Nancy.Core.Kernel` 之前定稿，否则引擎写完后要返工。

优先级：P0 在实现 Kernel 前解决；P1 随 Kernel 实现一并解决；P2 等出现业务用例再定。建议顺序：T6（独立、最小）→ T1–T3 → T4–T5 → T7。

修复方案是建议，不是定论。修完一项后，在总览表改状态，并勾掉该任务下的步骤。

## 任务总览

| 编号 | 问题 | 优先级 | 状态 | 发现日期 |
| --- | --- | --- | --- | --- |
| T1 | 事件总线语义未定义 | P0 | 待修复 | 2026-12-29 |
| T2 | 取消导致插件永久报废 | P0 | 待修复 | 2026-12-29 |
| T3 | 依赖声明与服务解析脱节 | P0 | 待修复 | 2026-12-29 |
| T4 | 服务注册表缺归属与清理 | P1 | 待修复 | 2026-12-29 |
| T5 | 缺少故障上报通道 | P1 | 待修复 | 2026-12-29 |
| T6 | 现有逻辑无单元测试 | P1 | 待修复 | 2026-12-29 |
| T7 | 端口与注册表衔接未定义 | P2 | 已完成 | 2026-12-29 |

状态取值：待修复、进行中、已完成、暂缓。

## T1 事件总线语义未定义

发现日期：2026-12-29 · 文件：`src/Core/Nancy.Core.Abstractions/Events/IKernelEventBus.cs`

**问题**：`PublishAsync` 没有约定四件事：处理器串行还是并行；一个处理器抛异常时其余是否继续；发布方是否等待全部处理器完成；是否按基类型派发。实现方和调用方会各自假设，行为不一致。

**修复**

- [ ] 顺序：按订阅顺序串行 `await`，发布方等待全部处理器完成。
- [ ] 异常：单个处理器抛异常不阻断其余处理器，全部执行后聚合为 `AggregateException` 抛给发布方。（待确认：另一种做法是隔离异常，改走 T5 的故障事件上报。）
- [ ] 派发：只按事件的精确类型匹配，不做基类型派发。
- [ ] 取消：令牌已取消时不再调用后续处理器，抛出 `OperationCanceledException`。
- [ ] 把以上四条写成 Kernel 的 xUnit 测试。代码注释限 20 字，写不下完整语义，以测试为准。

**完成标准**：四条语义各有一个通过的测试。

## T2 取消导致插件永久报废

发现日期：2026-12-29 · 文件：`src/Core/Nancy.Core.Abstractions/Plugins/PluginStateExtensions.cs`

**问题**：`Initializing` 和 `Starting` 被取消时只能转入 `Faulted`，而 `Faulted` 只能转入 `Disposed`。契约里没有重新创建插件实例的途径，一次取消或故障之后，该插件只能靠重启进程恢复。

**修复**

- [ ] 保留“实例一次性、`Faulted` 为终态”的规则，不加回退流转。回滚半初始化的实例比重建更容易出错。
- [ ] Kernel 的插件注册入口接收工厂 `Func<IPlugin>`，不接收现成实例。
- [ ] Kernel 提供“销毁并重建”操作：`Faulted → Disposed` 之后用工厂创建新实例，从 `Registered` 重新走流程。
- [ ] 测试：启动阶段被取消后，重建的实例能到达 `Running`。

**完成标准**：启动被取消或失败后，不重启进程就能恢复该插件，并有测试覆盖。

## T3 依赖声明与服务解析脱节

发现日期：2026-12-29 · 文件：`Plugins/PluginDescriptor.cs`、`Services/IServiceRegistry.cs`、`Plugins/IPluginContext.cs`（均在 `src/Core/Nancy.Core.Abstractions/` 下）

**问题**：插件用 ID 字符串声明前置依赖（`PluginDescriptor.Dependencies`），却用 `ResolveRequired<T>()` 按服务类型获取依赖，两者没有关联。漏声明依赖时编译和注册都不报错，是否出错取决于初始化顺序是否碰巧正确。

**修复**（公开契约不变，全部在 Kernel 实现内完成）

- [ ] Kernel 为每个插件创建独立的 `IPluginContext`，其 `Services` 是带调用方插件 ID 的注册表视图。
- [ ] 注册服务时记录“服务类型 → 提供者插件 ID”。
- [ ] 解析服务时校验：提供者必须是调用方自身或它直接声明的依赖，否则抛出带双方 ID 的异常。内核自身提供的服务不受此限制。
- [ ] 测试：未声明依赖却解析其服务时，抛出指明缺少哪条依赖声明的异常。

**完成标准**：漏声明的依赖在第一次解析时就失败，不再依赖初始化顺序。

## T4 服务注册表缺归属与清理

发现日期：2026-12-29 · 文件：`src/Core/Nancy.Core.Abstractions/Services/IServiceRegistry.cs`

**问题**：注册表只能注册现成实例，没有注销，也不记录提供者。插件进入 `Faulted` 或 `Disposed` 后，它注册的服务仍可被解析，其他插件会拿到已失效的对象。

**修复**

- [ ] 复用 T3 的“服务类型 → 提供者插件 ID”记录。
- [ ] 插件转入 `Faulted` 或 `Disposed` 时，Kernel 自动移除它注册的全部服务。
- [ ] 不向 `IServiceRegistry` 添加 `Unregister`，避免插件互相删除服务。
- [ ] 测试：插件销毁后，对它提供的服务调用 `TryResolve` 返回 `false`。

工厂注册和延迟创建暂不做，出现真实需求再加。

**完成标准**：已销毁或故障的插件，其服务无法再被解析，并有测试覆盖。

## T5 缺少故障上报通道

发现日期：2026-12-29 · 文件：`src/Core/Nancy.Core.Abstractions/Plugins/IPluginContext.cs`

**问题**：`IPluginContext` 只提供服务注册表和事件总线，没有日志或故障上报入口。Kernel 隔离故障插件时，捕获到的异常无处上报，与 AGENTS.md 第 7 条“禁止空 `catch` 吞异常”冲突。

**修复**（不新增日志抽象，保持零第三方依赖）

- [ ] 在 `Abstractions/Events` 下定义两个实现 `IKernelEvent` 的事件：`PluginStateChanged`（插件 ID、旧状态、新状态）和 `PluginFaulted`（插件 ID、异常）。
- [ ] Kernel 每次状态流转后发布 `PluginStateChanged`，捕获到插件异常时发布 `PluginFaulted`。
- [ ] 宿主程序订阅这两个事件，接入自己的日志。
- [ ] 测试：插件的 `StartAsync` 抛异常时，订阅方恰好收到一次 `PluginFaulted`。

**完成标准**：Kernel 捕获的每个插件异常都能被订阅方观察到，代码里没有空 `catch`。

## T6 现有逻辑无单元测试

发现日期：2026-12-29 · 文件：`tests/Nancy.Core.Kernel.Tests/`（目前没有任何测试文件）

**问题**：`PluginDescriptor` 的校验和 `CanTransitionTo` 流转表已经是可执行逻辑，但没有任何测试。AGENTS.md 第 5 条要求逻辑变更时运行 `dotnet test`，目前无测试可跑。

**修复**

- [ ] `PluginDescriptorTests`：空白 ID 或名称抛异常；首尾空白被去除；依赖去重且忽略大小写；自依赖抛异常；`dependencies` 为 `null` 时得到空列表。
- [ ] `PluginStateExtensionsTests`：15 条合法流转返回 `true`；用 `[Theory]` 枚举其余 66 种组合返回 `false`；`IsTransient` 只对 `Initializing`、`Starting`、`Stopping` 返回 `true`。
- [ ] `dotnet test Nancy.Kernel.slnx` 全部通过。

**完成标准**：两个测试类全部通过。这一项不依赖其他任务，可以最先做。

## T7 端口与注册表衔接未定义

发现日期：2026-12-29 · 文件：`src/Core/Nancy.Core.Application/`、`src/Core/Nancy.Core.Domain/`（均为空项目）

**问题**：README 规定 `Application` 层定义六边形端口，但端口的实现如何进入微内核的 `IServiceRegistry` 没有设计。`Domain` 和 `Application` 目前没有任何代码，也就没有业务用例可以验证方案。

**修复**（暂缓，等第一个真实业务用例出现）

- [x] 第一个用例落地时，把端口接口定义在 `Application`。
- [x] 适配器实现为插件，在 `InitializeAsync` 中把端口实现注册进 `IServiceRegistry`。
- [x] 用这个用例验证后，把约定写进 README 的“架构设计”一节。

**完成标准**：有一个用例从端口到适配器插件端到端跑通，README 记录了衔接约定。
