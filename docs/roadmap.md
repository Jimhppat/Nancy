# 开发路线图

本文档记录当前已完成进度，并仅向后规划 1 个紧邻阶段。

## 阶段 1：`Nancy.Core.Abstractions` 微内核契约层（已完成）

- [x] `Plugins/PluginState.cs` & `PluginStateExtensions.cs`：插件状态枚举与合法流转规则
- [x] `Plugins/PluginDescriptor.cs`：插件只读元数据与前置依赖校验
- [x] `Services/IServiceRegistry.cs`：单例服务契约注册与解析接口
- [x] `Events/IKernelEvent.cs` & `IKernelEventBus.cs`：内核异步事件与显式退订总线接口
- [x] `Plugins/IPluginContext.cs` & `IPlugin.cs`：插件上下文与生命周期主契约

## 阶段 2：`Nancy.Core.Kernel` 微内核引擎与单元测试（已完成）

- [x] `Services/ServiceRegistry.cs`：线程安全单例服务注册与解析实现
- [x] `Events/InMemoryKernelEventBus.cs`、`EventBucket.cs`、`EventSubscription.cs`：无锁快照异步事件总线与幂等退订句柄
- [x] `Plugins/PluginContext.cs`：受控插件运行上下文实现
- [x] `Plugins/PluginDependencyResolver.cs`：依赖拓扑排序、缺失依赖与循环依赖检测
- [x] `Plugins/PluginRegistration.cs`、`PluginLifecycleRunner.cs`、`KernelEngine.cs`：两阶段启动、逆序停机、异常回滚与异步销毁编排
- [x] `Nancy.Core.Kernel.Tests`：16 项单元测试全部通过

## 阶段 3：`Nancy.Core.Domain` 核心业务规则层（下一阶段）

- [ ] 对齐老化测试当前必需的核心业务规则后按需落地领域模型与单元测试
