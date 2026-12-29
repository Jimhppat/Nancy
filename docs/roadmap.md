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
- [x] `Events/InMemoryKernelEventBus.cs`、`EventBucket.cs`、`EventSubscription.cs`：无锁快照异步事件总线、零装箱同步快路径与幂等退订句柄
- [x] `Plugins/PluginContext.cs`：受控插件运行上下文实现
- [x] `Plugins/PluginDependencyResolver.cs`：依赖拓扑排序、缺失依赖与循环依赖检测
- [x] `Plugins/PluginRegistration.cs`、`PluginLifecycleRunner.cs`、`KernelEngine.cs`：两阶段启动、逆序停机、异常回滚与异步销毁编排
- [x] `Nancy.Core.Kernel.Tests`：16 项单元测试全部通过

## 阶段 3：`Nancy.Core.Domain` 老化测试核心领域层（已完成）

- [x] `Aging/AgingState.cs` & `AgingStateExtensions.cs`：产品老化状态枚举与终态流转守卫
- [x] `Aging/TestItemRule.cs`、`TestSample.cs`、`AgingItemStatus.cs`、`AgingFailureInfo.cs`：测试项合格区间、防抖阈值、值类型采样/状态快照与不良证据
- [x] `Aging/AgingSpecification.cs`：目标总时长、必测项唯一校验与整数索引映射
- [x] `Aging/ItemEvaluationTracker.cs` & `AgingSession.cs`：数组索引零分配采样、连续不良时间防抖、恢复清零、漏采拦截与到期合格结算聚合根
- [x] `Nancy.Core.Domain.Tests`：9 项领域规则单元测试全部通过

## 阶段 4：`Nancy.Core.Application` 六边形业务端口与用例编排（已完成）

- [x] `Aging/Models/` & `Aging/Events/`：`AgingSamplePoint`、`AgingSlotSnapshot`、`AgingSessionResult` 与 `AgingSessionStateChangedEvent` 值类型契约
- [x] `Aging/Ports/`：`IAgingControlPort`、`IAgingSampleIngressPort`、`IAgingSnapshotQueryPort` 输入端口与 `IAgingSlotPowerPort`、`IAgingResultSinkPort` 输出端口
- [x] `Aging/Services/`：`AgingSlotContext`、`AgingSlotRegistry`、`AgingTransitionExecutor` 与 `AgingOrchestrator` 零分配热路径调度及安全断电编排
- [x] `Aging/Plugins/AgingApplicationPlugin.cs`：微内核端口装配与停机自动断电保护插件
- [x] `Nancy.Core.Application.Tests`：8 项端口编排、微内核端到端装配与 0GC 内存分配验证测试全部通过

## 阶段 5：外围硬件与宿主适配器插件接入（下一阶段）

- [ ] 实现老化电源控制、数据采集与结果存储外围适配器插件，对接核心层六边形端口形成运行闭环
