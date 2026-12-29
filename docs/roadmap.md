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

## 阶段 3：`Nancy.Core.Domain` 老化测试核心领域层（已完成）

- [x] `Aging/AgingState.cs` & `AgingStateExtensions.cs`：产品老化状态枚举与终态流转守卫
- [x] `Aging/TestItemRule.cs`、`TestSample.cs`、`AgingFailureInfo.cs`：测试项合格区间、防抖阈值、采样记录与不良快照
- [x] `Aging/AgingSpecification.cs`：目标总时长与必测项规则集合校验
- [x] `Aging/ItemEvaluationTracker.cs` & `AgingSession.cs`：连续不良时间防抖、恢复清零、漏采拦截与到期合格结算聚合根
- [x] `Nancy.Core.Domain.Tests`：8 项领域规则单元测试全部通过

## 阶段 4：`Nancy.Core.Application` 六边形业务端口与用例编排（下一阶段）

- [ ] 定义老化测试输入/输出端口（Ports）并编排老化启动、采样输入、进度结算及内核事件发布用例
