# Nancy

基于 .NET 10 构建的高内聚、强解耦模块化内核系统。当前阶段专注于纯后端核心开发，与前端展示层及底层硬件驱动彻底解耦。

## 技术栈

- **运行时与语言**：.NET 10 (`net10.0`)、C# 14（全局启用 `Nullable` 与 `ImplicitUsings`）
- **单元测试**：xUnit

## 架构设计

核心采用 **微内核（Microkernel）+ 六边形架构（Hexagonal / Ports & Adapters）** 四库正交设计，内核与业务核心均保持零第三方库、零 UI、零具体硬件依赖：

- **领域层（`Nancy.Core.Domain`）**：零依赖最内圈，承载核心实体、值对象、状态机与系统级业务规则。
- **应用与端口层（`Nancy.Core.Application`）**：引用 `Domain` 与 `Abstractions`，定义六边形输入/输出业务端口（Ports）并编排业务用例流程。
- **微内核契约层（`Nancy.Core.Abstractions`）**：零依赖，定义插件生命周期契约、内核上下文及服务/事件总线抽象。
- **微内核引擎层（`Nancy.Core.Kernel`）**：仅依赖 `Abstractions`，负责插件注册、依赖拓扑解析、生命周期状态机编排与内核通信，与具体业务完全解耦。
- **外围适配器插件层（`Nancy.Plugins.*`）**：全部作为 `IPlugin` 挂载于微内核外围，包含本地掉电安全检查点/结果归档插件（`Storage`）、双定时器看门狗巡检与检查点调度插件（`Scheduler`），以及支持故障注入与全链路 0GC 批量扫描的虚拟老化柜电源/采集仿真插件（`Simulation`）。

## 目录结构

```text
Nancy/
├── Directory.Build.props                # 统一编译配置 (net10.0 / C# 14 / Nullable)
├── Nancy.Kernel.slnx                    # 后端核心与外围插件解决方案
├── docs/                                # 架构手册、开发路线图与架构决策记录 (ADR)
├── src/
│   ├── Core/
│   │   ├── Nancy.Core.Domain/           # 核心领域模型与业务规则（零依赖）
│   │   ├── Nancy.Core.Application/      # 六边形业务端口 (Ports) 与零分配用例编排
│   │   ├── Nancy.Core.Abstractions/     # 纯微内核插件与通信契约（零依赖）
│   │   └── Nancy.Core.Kernel/           # 纯微内核引擎实现
│   └── Plugins/
│       ├── Nancy.Plugins.Storage/       # 本地原子双代检查点与 JSONL 结果归档插件
│       ├── Nancy.Plugins.Scheduler/     # 后台周期看门狗巡检与检查点刷盘调度插件
│       └── Nancy.Plugins.Simulation/    # 虚拟老化柜电源/急停与 0GC 批量采集仿真插件
└── tests/
    ├── Nancy.Core.Application.Tests/    # 应用层端口编排、工控安全与 0GC 验证测试
    ├── Nancy.Core.Domain.Tests/         # 老化领域业务规则单元测试
    ├── Nancy.Core.Kernel.Tests/         # 微内核单元与集成测试
    └── Nancy.Plugins.Tests/             # 外围插件掉电存储、五插件闭环与 0GC 扫描测试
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
