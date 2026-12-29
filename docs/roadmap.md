# 开发路线图

本文档记录当前已完成进度，并仅向后规划 1 个紧邻阶段。

## 阶段 1：`Nancy.Core.Abstractions` 微内核契约层（已完成）

- [x] `Plugins/PluginState.cs` & `PluginStateExtensions.cs`：插件状态枚举与合法流转规则
- [x] `Plugins/PluginDescriptor.cs`：插件只读元数据与前置依赖校验
- [x] `Services/IServiceRegistry.cs`：单例服务契约注册与解析接口
- [x] `Events/IKernelEvent.cs`、`IKernelEventBus.cs`、`PluginStateChanged.cs` & `PluginFaulted.cs`：内核异步事件总线与插件状态/故障上报事件契约
- [x] `Plugins/IPluginContext.cs` & `IPlugin.cs`：插件上下文与生命周期主契约

## 阶段 2：`Nancy.Core.Kernel` 微内核引擎与单元测试（已完成）

- [x] `Services/ServiceRegistry.cs` & `PluginScopedServiceRegistry.cs`：记录服务归属、强制校验插件依赖声明边界并在故障/销毁时自动清理服务
- [x] `Events/InMemoryKernelEventBus.cs`、`EventBucket.cs` & `EventSubscription.cs`：精确类型无锁快照派发、0GC 同步快路径、异常隔离聚合与幂等退订句柄
- [x] `Plugins/PluginContext.cs` & `PluginDependencyResolver.cs`：插件受限上下文与依赖拓扑排序、缺失/循环依赖检测
- [x] `Plugins/PluginRegistration.cs`、`PluginStateCoordinator.cs`、`PluginLifecycleRunner.cs` & `KernelEngine.cs`：工厂注册、两阶段启动、逆序停机、异常回滚、状态/故障事件广播与 `RebuildPluginAsync` 故障重建
- [x] `Nancy.Core.Kernel.Tests`：116 项单元与集成测试全部通过

## 阶段 3：`Nancy.Core.Domain` 老化测试核心领域层（已完成）

- [x] `Aging/AgingState.cs` & `AgingStateExtensions.cs`：产品老化状态枚举与终态流转守卫
- [x] `Aging/TestItemRule.cs`、`TestSample.cs`、`AgingItemStatus.cs` & `AgingFailureInfo.cs`：测试项合格区间、防抖阈值、值类型采样/状态快照与不良证据
- [x] `Aging/AgingSpecification.cs`：目标总时长、必测项唯一校验与整数索引映射
- [x] `Aging/ItemEvaluationTracker.cs` & `AgingSession.cs`：数组索引零分配采样、时间水位线校验、连续不良时间防抖、恢复清零、漏采拦截与到期合格结算聚合根
- [x] `Nancy.Core.Domain.Tests`：9 项领域规则单元测试全部通过

## 阶段 4：`Nancy.Core.Application` 六边形业务端口与用例编排（已完成）

- [x] `Aging/Models/` & `Aging/Events/`：`AgingSamplePoint`、`AgingSlotSnapshot`、`AgingSessionResult` 与 `AgingSessionStateChangedEvent` 值类型契约
- [x] `Aging/Ports/`：`IAgingControlPort`、`IAgingSampleIngressPort`、`IAgingSnapshotQueryPort` 输入端口与 `IAgingSlotPowerPort`、`IAgingResultSinkPort` 输出端口
- [x] `Aging/Services/`：`AgingSlotContext`、`AgingSlotRegistry`、`AgingTransitionExecutor` 与 `AgingOrchestrator` 零分配热路径调度、时钟偏斜防护、安全断电与异步资源排空
- [x] `Aging/Plugins/AgingApplicationPlugin.cs`：微内核端口装配、运行态上电门控与停机自动断电保护插件
- [x] `Nancy.Core.Application.Tests`：9 项端口编排、时钟偏斜、微内核端到端装配与 0GC 内存分配验证测试全部通过

## 阶段 5：外围硬件与宿主适配器插件接入（下一阶段）

- [ ] 实现老化电源控制、数据采集与结果存储外围适配器插件，对接核心层六边形端口形成运行闭环
