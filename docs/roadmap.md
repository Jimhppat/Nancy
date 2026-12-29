# 开发路线图

本文档记录当前已完成进度，并仅向后规划 1 个紧邻阶段。

## 阶段 1：`Nancy.Core.Abstractions` 微内核契约层（已完成）

- [x] `Plugins/PluginState.cs` & `PluginStateExtensions.cs`：插件状态枚举与合法流转规则
- [x] `Plugins/PluginDescriptor.cs`：插件只读元数据与前置依赖校验
- [x] `Services/IServiceRegistry.cs`：单例服务契约注册与解析接口
- [x] `Events/IKernelEvent.cs` & `IKernelEventBus.cs`：内核异步事件与显式退订总线接口
- [x] `Plugins/IPluginContext.cs` & `IPlugin.cs`：插件上下文与生命周期主契约

## 阶段 2：`Nancy.Core.Kernel` 微内核引擎与单元测试（下一阶段）

- [ ] `Services/ServiceRegistry.cs`：实现 `IServiceRegistry`
- [ ] `Events/InMemoryKernelEventBus.cs`：实现 `IKernelEventBus` 与 `IDisposable` 退订释放
- [ ] `Plugins/PluginContext.cs`：实现 `IPluginContext`
- [ ] `Plugins/PluginDependencyResolver.cs`：基于 `Dependencies` 进行拓扑排序、缺失依赖与循环依赖检测
- [ ] `KernelEngine.cs`：驱动插件注册、两阶段启动、逆序停机与异常回滚释放
- [ ] `Nancy.Core.Kernel.Tests`：覆盖状态流转、元数据校验、服务注册、事件总线、依赖排序与生命周期编排测试
