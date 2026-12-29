# 开发路线图

本文档记录当前已完成进度，并仅向后规划 1 个紧邻阶段。

## 阶段 1：`Nancy.Core.Abstractions` 微内核契约层（已完成）

- [x] `Plugins/PluginState.cs` & `PluginStateExtensions.cs`：插件状态枚举与合法流转规则
- [x] `Plugins/PluginDescriptor.cs`：插件只读元数据与前置依赖校验
- [x] `Services/IServiceRegistry.cs`：单例服务契约注册与解析接口
- [x] `Events/IKernelEvent.cs`、`IKernelEventBus.cs`、`PluginStateChanged.cs` & `PluginFaulted.cs`：内核异步事件总线与插件状态/故障上报事件契约
- [x] `Plugins/IPluginContext.cs` & `IPlugin.cs`：带运行期主动报障 `ReportFaultAsync` 的插件上下文与生命周期主契约

## 阶段 2：`Nancy.Core.Kernel` 微内核引擎与单元测试（已完成）

- [x] `Services/ServiceRegistry.cs` & `PluginScopedServiceRegistry.cs`：记录服务归属、强制校验插件依赖声明边界并在故障/销毁时自动清理服务
- [x] `Events/InMemoryKernelEventBus.cs`、`EventBucket.cs` & `EventSubscription.cs`：精确类型无锁快照派发、0GC 同步快路径、异常隔离聚合与幂等退订句柄
- [x] `Plugins/PluginContext.cs` & `PluginDependencyResolver.cs`：运行期主动报障上下文与依赖拓扑排序、缺失/循环依赖检测
- [x] `Plugins/PluginRegistration.cs`、`PluginStateCoordinator.cs`、`PluginLifecycleRunner.cs` & `KernelEngine.cs`：工厂注册、两阶段启动、单插件硬超时逆序停机保护、异常回滚、状态/故障事件广播与 `RebuildPluginAsync` 故障重建
- [x] `Nancy.Core.Kernel.Tests`：118 项单元与集成测试全部通过

## 阶段 3：`Nancy.Core.Domain` 老化测试核心领域层（已完成）

- [x] `Aging/AgingState.cs`、`AgingStateExtensions.cs`、`AgingFaultKind.cs` & `SampleRejectReason.cs`：区分产品不良与传感器/通信设备故障的 6 态流转守卫及无异常拒绝码
- [x] `Aging/TestItemRule.cs`、`TestSample.cs`、`AgingItemStatus.cs` & `AgingFailureInfo.cs`：软防抖限 + 硬极限 0ms 瞬断双层阈值、非有限读数传感器故障分级与单调时钟快照
- [x] `Aging/AgingSpecification.cs`：目标总时长、采样失联看门狗阈值、必测项唯一校验与整数索引映射
- [x] `Aging/ItemEvaluationTracker.cs` & `AgingSession.cs`：单调相对耗时计时、断点续跑历史时长累加、无异常热路径采样与看门狗主动巡检聚合根
- [x] `Nancy.Core.Domain.Tests`：7 项覆盖双层阈值、看门狗与断点续跑的领域测试全部通过

## 阶段 4：`Nancy.Core.Application` 六边形业务端口与工控安全编排（已完成）

- [x] `Aging/Models/` & `Aging/Events/`：单调时钟采样点、无异常状态码、批量/巡检摘要、故障锁死快照、掉电检查点与硬件锁死告警事件
- [x] `Aging/Ports/`：三大输入端口（控制/续跑/巡检/解锁、无异常采样输入、定长快照/检查点查询）与三大输出端口（电源与总急停、结果归档、检查点持久化）
- [x] `Aging/Services/`：开机定长工位数组预分配、0GC 采样与看门狗巡检引擎、主控与旁路事件单向隔离、断电重试与触点粘连锁死急停、复用缓冲检查点刷盘
- [x] `Aging/Plugins/AgingApplicationPlugin.cs`：微内核定长通道端口装配、运行态上电门控与停机自动断电保护插件
- [x] `Nancy.Core.Application.Tests`：9 项覆盖系统校时跳变免疫、脏数据隔离、触点粘连总急停、47h 掉电续跑与 0GC 线程分配验证测试全部通过

## 阶段 5：外围掉电存储、后台调度与虚拟老化柜仿真插件（已完成）

- [x] `Nancy.Plugins.Storage`：64 位校验和二进制编码、物理刷盘双代备份原子替换检查点库 `AtomicFileCheckpointStore`、追加写盘归档器 `JsonLinesResultSinkStore` 与 `LocalStoragePlugin`
- [x] `Nancy.Plugins.Scheduler`：基于双 `PeriodicTimer` 的全机台看门狗巡检与检查点周期落盘插件 `AgingSchedulerPlugin`，支持单拍异常隔离与运行期致命故障上报
- [x] `Nancy.Plugins.Simulation`：定长预分配虚拟老化柜状态 `SimulatedCabinetState`（支持过流、短路、断线 `NaN`、静默失联与触点粘连故障注入）、被驱动电源插件 `SimulatedPowerPlugin` 与 0GC 批量采集插件 `SimulatedDaqPlugin`
- [x] `Nancy.Plugins.Tests`：5 项覆盖主文件损坏回退 `.bak`、五插件全自动闭环、跨重启磁盘检查点续跑与 500 轮 `ScanOnceAsync` 0GC 分配测试全部通过（全库共 139 项测试通过）

## 阶段 6：Avalonia MVVM 工业老化柜监控上位机宿主（已完成）

- [x] `Nancy.Host.Desktop/Mvvm` & `Runtime`：手写轻量 MVVM 基类、防重入 `AsyncRelayCommand`、`Dispatcher.UIThread` 调度器与五插件微内核宿主运行时 `AgingCabinetRuntime`
- [x] `Nancy.Host.Desktop/ViewModels`：定长预分配工位卡片与通道行原地刷新、整柜汇总指标、一键掉电检查点续跑恢复、现场故障注入演练与 200 条上限告警日志流
- [x] `Nancy.Host.Desktop/Views`：全量声明 `x:DataType` 编译绑定的工控暗色主控台视图（`MainWindow`、`SlotMatrixView`、`SlotInspectorView`、`AlarmFeedView`），`*.axaml.cs` 零业务逻辑
- [x] `Nancy.Host.Desktop.Tests`：4 项覆盖单工位采样与触点粘连总急停解锁、重启检查点一键续跑、告警上限防泄漏及 `Avalonia.Headless.XUnit` 主窗口渲染批量启停测试全部通过（全库共 143 项测试通过）

## 阶段 7：真实工控硬件通讯驱动插件接入（下一阶段）

- [ ] 实现真实老化电源/采集仪硬件通讯适配器插件（如 Modbus RTU/TCP 或串口协议插件），在不改动核心层与上位机视图的前提下可插拔替换仿真插件接入实机
