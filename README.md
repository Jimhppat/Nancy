# Nancy

基于 .NET 10 构建的高内聚、强解耦**工业控制与老化测试通用后端开发框架**。框架全量生产代码保持**零第三方 NuGet 依赖、零 UI 耦合、零具体硬件驱动实现**，专注于微内核生命周期机制、工控老化安全领域规则、纯抽象硬件数据管道契约及掉电安全通用插件。

## 技术栈

- **运行时与语言**：.NET 10 (`net10.0`)、C# 14（全局启用 `Nullable` 与 `ImplicitUsings`）
- **单元测试**：xUnit

## 架构设计

核心严格遵循 **四库正交结构（微内核 + 六边形端口与抽象硬件管道）**（详见 [ADR 0001](docs/adr/0001-decoupled-four-layer-core.md)）：

- **微内核契约层（`Nancy.Core.Abstractions`）**：零依赖，定义插件生命周期契约、运行期主动报障上下文、服务注册表及异步事件总线抽象。
- **微内核引擎层（`Nancy.Core.Kernel`）**：仅依赖 `Abstractions`，实现依赖拓扑排序、插件服务作用域隔离、0GC 值类型事件派发及带单插件硬超时保护的逆序安全停机。
- **老化领域层（`Nancy.Core.Domain`）**：零依赖最内圈，承载单调时钟老化状态机、软防抖 + 硬极限 0ms 瞬断双层保护阈值、看门狗失联判定与断点续跑时长累加。
- **应用与抽象管道契约层（`Nancy.Core.Application`）**：引用 `Domain` 与 `Abstractions`，一方面编排定长工位数组、分闸重试急停与检查点刷盘用例，另一方面在 `Aging/Hardware/` 中定义**零具体实现的纯抽象硬件接入与数据管道契约**（泛型模块寻址 `IChannelTopology<TAddress>` / `ISlotPowerTopology<TAddress>`、C# 14 `allows ref struct` 零分配帧解码段 `IFrameDecodeStage<TRawFrame>` 与自驱动采集管道 `IAcquisitionPipeline`）。
- **通用框架基础设施插件（`Nancy.Plugins.*`）**：仅包含跨项目通用的本地物理刷盘双代备份检查点/结果归档插件（`Storage`）与双 `PeriodicTimer` 后台看门狗/存盘调度插件（`Scheduler`）。

## 目录结构

```text
Nancy/
├── AGENTS.md                            # 框架编码规范、架构红线与工控 0GC 准则
├── Directory.Build.props                # 统一编译配置 (net10.0 / C# 14 / Nullable)
├── Nancy.Kernel.slnx                    # 纯后端通用框架解决方案 (零第三方生产依赖)
├── docs/                                # 架构手册、开发路线图与架构决策记录 (ADR)
├── src/
│   ├── Core/
│   │   ├── Nancy.Core.Abstractions/     # 纯微内核插件与通信契约（零依赖）
│   │   ├── Nancy.Core.Kernel/           # 纯微内核引擎实现
│   │   ├── Nancy.Core.Domain/           # 核心老化领域模型与安全规则（零依赖）
│   │   └── Nancy.Core.Application/      # 六边形端口、纯抽象硬件管道契约与 0GC 编排
│   └── Plugins/
│       ├── Nancy.Plugins.Storage/       # 本地原子双代检查点与 JSONL 结果归档通用插件
│       └── Nancy.Plugins.Scheduler/     # 后台周期看门狗巡检与检查点刷盘通用调度插件
└── tests/
    ├── Nancy.Core.Application.Tests/    # 应用编排、异构模块抽象管道与 0GC 验证测试
    ├── Nancy.Core.Domain.Tests/         # 老化领域业务规则单元测试
    ├── Nancy.Core.Kernel.Tests/         # 微内核单元与集成测试
    └── Nancy.Plugins.Tests/             # 掉电安全存储与定时调度通用插件集成测试
```

## 文档索引

- [核心架构与契约设计说明](docs/architecture.md)
- [开发路线图与维护清单](docs/roadmap.md)
- [架构决策记录 (ADR)](docs/adr/0001-decoupled-four-layer-core.md)

## 构建与验证

```powershell
dotnet build Nancy.Kernel.slnx
dotnet test Nancy.Kernel.slnx
```

## 分支规范

- `main`：稳定主分支，仅接受验证通过的代码合并。
- `dev`：日常开发集成分支。
