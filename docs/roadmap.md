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
- [x] `Nancy.Plugins.Simulation`：纯物理通道级虚拟开关/断路器、轮询 ADC 卡与 CAN 推流参考模块（彻底剥离业务工位依赖）
- [x] `Nancy.Plugins.Tests`：4 项覆盖主文件损坏回退 `.bak`、多模块拓扑管道闭环与跨重启磁盘检查点续跑测试全部通过

## 阶段 6：Avalonia MVVM 工业老化监控上位机宿主（已完成）

- [x] `Nancy.Host.Desktop/Mvvm` & `Runtime`：轻量 MVVM 基类、防重入 `AsyncRelayCommand`、`Dispatcher.UIThread` 调度器与可插拔项目画像 `AgingProjectProfile` 宿主运行时
- [x] `Nancy.Host.Desktop/ViewModels` & `Views`：零具体仿真类耦合，按项目画像动态预分配任意通道数与定长工位矩阵，全量 `x:DataType` 编译绑定且 `*.axaml.cs` 零业务逻辑
- [x] `Nancy.Host.Desktop.Tests`：5 项覆盖跨分区多模块采样与急停解锁、4 通道光模块自定义项目画像零改适配、检查点续跑、告警上限与无头窗口渲染测试全部通过

## 阶段 7：`Nancy.Core.Hardware` 硬件模块接入契约、拓扑与 0GC 数据管道（已完成）

- [x] `Modules/` & `Registry/`：定义轮询采集 `IPolledAcquisitionModule`、主动推流 `IPushedAcquisitionModule` + `IHardwareSampleSink`、通道开关 `IPowerSwitchModule`、安全急停 `IEmergencyBreakerModule`、质量码 `RawChannelQuality` 与整数句柄模块注册表
- [x] `Topology/`：实现线性标定 `LinearSignalScale` 与声明式物理通道 <-> 业务工位拓扑映射表 `HardwareTopologyTable`，支持上电前快败接线校验
- [x] `Pipeline/` & `Plugins/`：实现预编译 O(1) 查找的零分配推拉汇聚标定管道 `HardwareAcquisitionPipeline`、多模块电源路由器 `HardwarePowerRouter` 及三大微内核硬件桥接插件
- [x] `Nancy.Core.Hardware.Tests`：5 项覆盖拓扑越界快败、多模块分区急停路由、推拉混合 `4~20mA` 标定与单模块故障隔离、跨项目换模块及 500 轮管道 `0 Bytes` 分配测试全部通过（全库共 148 项测试通过）

## 阶段 8：外部声明式项目画像配置与模块插件动态装载（下一阶段）

- [ ] 支持从外部配置文件反序列化项目老化规则与 `HardwareTopologyTable`，并按插件目录动态扫描装载外部项目硬件模块 DLL，实现换项目免重新编译宿主交付
