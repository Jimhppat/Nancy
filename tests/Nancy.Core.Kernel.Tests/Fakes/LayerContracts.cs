namespace Nancy.Core.Kernel.Tests.Fakes;

// 仅用于表达启动先后关系的下层标记契约
internal interface ILowerLayer;

// 仅用于表达启动先后关系的中层标记契约
internal interface IMiddleLayer;

// 同时实现全部分层标记契约的测试服务
internal sealed class LayerService : ILowerLayer, IMiddleLayer;
