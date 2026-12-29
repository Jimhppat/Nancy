# Nancy

基于 .NET 10 构建的高内聚、强解耦**工业老化测试通用开发框架**。框架核心层只定义微内核机制、老化领域规则、硬件模块接入契约、声明式通道拓扑与 0GC 数据采集/控制路由管道，与具体硬件通信协议及具体产线项目彻底解耦。

## 技术栈

- **运行时与语言**：.NET 10 (`net10.0`)、C# 14（全局启用 `Nullable` 与 `ImplicitUsings`）
- **上位机宿主界面**：Avalonia UI 11.3（严格 MVVM + 全量 `x:DataType` 编译绑定，仅在 `Nancy.Host.Desktop` 引入）
- **单元测试与无头 UI 测试**：xUnit、`Avalonia.Headless.XUnit`

## 架构设计

核心采用 **微内核（Microkernel）+ 六边形端口（Hexagonal）+ 硬件模块拓扑管道** 正交分层，核心层全部保持零第三方库、零 UI、零具体硬件驱动依赖：

- **领域层（`Nancy.Core.Domain`）**：零依赖最内圈，承载单调时钟老化状态机、软/硬双层保护阈值与看门狗规则。
- **应用与端口层（`Nancy.Core.Application`）**：引用 `Domain` 与 `Abstractions`，定义六边形业务输入/输出端口并编排定长工位、断电重试急停与掉电检查点。
- **硬件契约与 0GC 管道层（`Nancy.Core.Hardware`）**：引用 `Application` 与 `Abstractions`，定义轮询/推流采集模块、开关与急停模块标准契约、上电前快败校验拓扑表 `HardwareTopologyTable`，以及预编译 O(1) 零分配采集标定管道与多模块电源路由器。
- **微内核契约与引擎层（`Nancy.Core.Abstractions` & `Nancy.Core.Kernel`）**：负责插件依赖拓扑排序、服务作用域隔离、0GC 事件总线与带单插件硬超时的逆序安全停机。
- **外围插件层（`Nancy.Plugins.*`）**：包含本地双代备份检查点/结果存储（`Storage`）、双定时器看门狗与存盘调度（`Scheduler`），以及仅依赖 `Nancy.Core.Hardware` 物理通道契约的虚拟模块参考实现（`Simulation`）。
- **可插拔画像桌面宿主（`Nancy.Host.Desktop`）**：基于 `AgingProjectProfile` 动态装配不同项目的硬件模块插件、通道拓扑、动态测试项与单位，换项目换模块无需改动框架与界面代码。

## 目录结构

```text
Nancy/
├── Directory.Build.props                # 统一编译配置 (net10.0 / C# 14 / Nullable)
├── Nancy.Kernel.slnx                    # 框架核心、外围插件与上位机宿主解决方案
├── docs/                                # 架构手册、开发路线图与架构决策记录 (ADR)
├── src/
│   ├── Core/
│   │   ├── Nancy.Core.Domain/           # 核心领域模型与业务规则（零依赖）
│   │   ├── Nancy.Core.Application/      # 六边形业务端口 (Ports) 与零分配用例编排
│   │   ├── Nancy.Core.Hardware/         # 硬件模块接入契约、通道拓扑表与 0GC 采集/路由管道
│   │   ├── Nancy.Core.Abstractions/     # 纯微内核插件与通信契约（零依赖）
│   │   └── Nancy.Core.Kernel/           # 纯微内核引擎实现
│   ├── Plugins/
│   │   ├── Nancy.Plugins.Storage/       # 本地原子双代检查点与 JSONL 结果归档插件
│   │   ├── Nancy.Plugins.Scheduler/     # 后台周期看门狗巡检与检查点刷盘调度插件
│   │   └── Nancy.Plugins.Simulation/    # 纯物理通道级虚拟采集(推/拉)与继电器参考模块
│   └── Hosts/
│       └── Nancy.Host.Desktop/          # 基于项目画像动态装配的 Avalonia MVVM 监控宿主
└── tests/
    ├── Nancy.Core.Application.Tests/    # 应用层端口编排、工控安全与 0GC 验证测试
    ├── Nancy.Core.Domain.Tests/         # 老化领域业务规则单元测试
    ├── Nancy.Core.Hardware.Tests/       # 拓扑快败、推拉标定、跨项目换模块与管道 0GC 测试
    ├── Nancy.Core.Kernel.Tests/         # 微内核单元与集成测试
    ├── Nancy.Host.Desktop.Tests/        # 上位机动态项目画像与 Avalonia Headless 测试
    └── Nancy.Plugins.Tests/             # 外围插件掉电存储与端到端拓扑闭环测试
```

## 文档索引

- [核心架构与契约设计说明](docs/architecture.md)
- [开发路线图与维护清单](docs/roadmap.md)
- [架构决策记录 (ADR)](docs/adr/0001-decoupled-four-layer-core.md)

## 构建与验证

```powershell
dotnet build Nancy.Kernel.slnx
dotnet test Nancy.Kernel.slnx
dotnet run --project src/Hosts/Nancy.Host.Desktop
```

## 分支规范

- `main`：稳定主分支，仅接受验证通过的代码合并。
- `dev`：日常开发集成分支。
