# 当前架构说明

## 1. 工程与依赖关系

当前解决方案 `Nancy.Kernel.slnx` 包含 4 个核心类库与 1 个测试工程，统一通过根目录 `Directory.Build.props` 锁定 `net10.0`、`C# 14` 与 `Nullable`：

```mermaid
flowchart TD
    Kernel["Nancy.Core.Kernel"] --> Abstractions["Nancy.Core.Abstractions"]
    Application["Nancy.Core.Application"] --> Abstractions
    Application --> Domain["Nancy.Core.Domain"]
    Tests["Nancy.Core.Kernel.Tests"] --> Kernel
    Tests --> Abstractions
```

- **`Nancy.Core.Abstractions`**：已落地微内核插件、服务注册与事件总线契约（零外部依赖）。
- **`Nancy.Core.Kernel`**：已建立空工程，仅引用 `Nancy.Core.Abstractions`。
- **`Nancy.Core.Domain`**：已建立空工程（零外部依赖）。
- **`Nancy.Core.Application`**：已建立空工程，引用 `Nancy.Core.Domain` 与 `Nancy.Core.Abstractions`。
- **`Nancy.Core.Kernel.Tests`**：已建立 `xUnit` 测试工程，引用 `Nancy.Core.Abstractions` 与 `Nancy.Core.Kernel`。

## 2. 已落地模块：`Nancy.Core.Abstractions`

### 2.1 插件状态与流转规则（`Plugins/PluginState` & `PluginStateExtensions`）

`PluginState` 记录单个软件插件模块的生命周期状态，共 9 个状态：

- 正常生命周期路径：`Registered -> Initializing -> Initialized -> Starting -> Running -> Stopping -> Stopped -> Disposed`
- 过渡状态（`IsTransient`）：`Initializing`、`Starting`、`Stopping`
- 故障隔离与终态约束（`CanTransitionTo`）：
  - `Initializing`、`Starting`、`Running`、`Stopping` 异常时可转入 `Faulted`；
  - `Registered`、`Initialized`、`Stopped`、`Faulted` 均可直接转入 `Disposed`；
  - `Stopped` 允许重新转入 `Starting`，而 `Faulted` 仅允许转入 `Disposed`，`Disposed` 为不可逆终态。

### 2.2 插件元数据与主契约（`Plugins/PluginDescriptor`、`IPluginContext`、`IPlugin`）

- **`PluginDescriptor`**：封装只读的 `Id`、`Name`、`Version` 与 `Dependencies`（构造时执行非空校验、忽略大小写去重及自依赖拦截）。
- **`IPluginContext`**：向插件暴露 `IServiceRegistry Services` 与 `IKernelEventBus EventBus`。
- **`IPlugin`**：继承 `IAsyncDisposable`，声明 `Descriptor` 以及支持 `CancellationToken` 的 `InitializeAsync`、`StartAsync`、`StopAsync`。

### 2.3 服务注册与事件总线契约（`Services` & `Events`）

- **`IServiceRegistry`**：定义单例契约注册 `Register<TService>`、安全解析 `TryResolve<TService>` 与必需依赖解析 `ResolveRequired<TService>`。
- **`IKernelEvent` & `IKernelEventBus`**：所有内核事件实现 `IKernelEvent`（含 `OccurredAt` 时间戳）；总线提供异步发布 `PublishAsync<TEvent>` 与返回 `IDisposable` 退订句柄的 `Subscribe<TEvent>`。
