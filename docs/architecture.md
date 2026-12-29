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

- **`Nancy.Core.Abstractions`**：已实现微内核插件、服务注册与事件总线契约（零外部依赖）。
- **`Nancy.Core.Kernel`**：已实现微内核引擎（仅依赖 `Nancy.Core.Abstractions`）。
- **`Nancy.Core.Domain`**：当前为空工程（零外部依赖）。
- **`Nancy.Core.Application`**：当前为空工程，引用 `Nancy.Core.Domain` 与 `Nancy.Core.Abstractions`。
- **`Nancy.Core.Kernel.Tests`**：已实现 16 项 `xUnit` 单元与集成测试，覆盖契约与微内核引擎。

## 2. 已落地模块：`Nancy.Core.Abstractions`

- **`Plugins/PluginState` & `PluginStateExtensions`**：定义 9 阶段插件状态枚举、`CanTransitionTo` 流转守卫与 `IsTransient` 过渡态判断。
- **`Plugins/PluginDescriptor`**：封装只读的 `Id`、`Name`、`Version` 与 `Dependencies`（含忽略大小写去重及自依赖拦截）。
- **`Plugins/IPluginContext` & `IPlugin`**：暴露受控上下文（`Services` + `EventBus`）及支持 `CancellationToken` 与 `IAsyncDisposable` 的插件生命周期契约。
- **`Services/IServiceRegistry`**：定义单例契约注册 `Register`、尝试解析 `TryResolve` 与必需依赖解析 `ResolveRequired`。
- **`Events/IKernelEvent` & `IKernelEventBus`**：定义带 `OccurredAt` 时间戳的事件标记契约、异步发布 `PublishAsync` 与返回 `IDisposable` 的订阅 `Subscribe`。

## 3. 已落地模块：`Nancy.Core.Kernel`

- **`Services/ServiceRegistry`**：基于 `ConcurrentDictionary` 的线程安全单例服务注册表，拦截重复注册与缺失服务。
- **`Events/InMemoryKernelEventBus`、`EventBucket`、`EventSubscription`**：按事件类型分桶存储只读处理器快照，实现无锁异步派发、值类型事件无装箱传递及 `IDisposable` 幂等退订。
- **`Plugins/PluginContext`**：组装 `IServiceRegistry` 与 `IKernelEventBus` 提供给插件初始化阶段使用。
- **`Plugins/PluginDependencyResolver`**：基于入度拓扑排序解析启动顺序，检测重复插件 ID、缺失前置依赖与循环依赖。
- **`Plugins/PluginRegistration` & `PluginLifecycleRunner`**：封装单插件线程安全状态转换，执行有序全量 `InitializeAsync`、带异常逆序回滚的 `StartAsync`、逆序 `StopAsync` 与逆序 `DisposeAsync`。
- **`KernelEngine`**：微内核顶层门面，通过异步信号量串行管控插件注册冻结、启动、停止、状态查询及引擎资源销毁。
