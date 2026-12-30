using Nancy.Core.Abstractions.Plugins;

namespace Nancy.Core.Kernel.Tests.Fakes;

// 记录生命周期调用轨迹的测试假插件
internal sealed class RecordingPlugin : IPlugin
{
    private readonly List<string> _timeline;
    private readonly Func<IPluginContext, CancellationToken, Task>? _onInitialize;
    private readonly Func<CancellationToken, Task>? _onStart;
    private readonly Func<CancellationToken, Task>? _onStop;

    // 构建可声明契约供需并注入阶段行为的测试插件
    public RecordingPlugin(
        string id,
        List<string> timeline,
        IEnumerable<Type>? provides = null,
        IEnumerable<Type>? requires = null,
        IEnumerable<Type>? optional = null,
        IEnumerable<Type>? collects = null,
        Func<IPluginContext, CancellationToken, Task>? onInitialize = null,
        Func<CancellationToken, Task>? onStart = null,
        Func<CancellationToken, Task>? onStop = null)
    {
        Descriptor = new PluginDescriptor(id, id, new Version(1, 0, 0), provides, requires, optional, collects);
        _timeline = timeline;
        _onInitialize = onInitialize;
        _onStart = onStart;
        _onStop = onStop;
    }

    public PluginDescriptor Descriptor { get; }

    // 记录初始化事件、注册分层标记并执行自定义钩子
    public async Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _timeline.Add($"init:{Descriptor.Id}");
        RegisterDeclaredLayers(context);

        if (_onInitialize is not null)
        {
            await _onInitialize(context, cancellationToken);
        }
    }

    // 记录启动事件并执行自定义钩子
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        _timeline.Add($"start:{Descriptor.Id}");
        if (_onStart is not null)
        {
            await _onStart(cancellationToken);
        }
    }

    // 记录停止事件并执行自定义钩子
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        _timeline.Add($"stop:{Descriptor.Id}");
        if (_onStop is not null)
        {
            await _onStop(cancellationToken);
        }
    }

    // 记录销毁事件
    public ValueTask DisposeAsync()
    {
        _timeline.Add($"dispose:{Descriptor.Id}");
        return ValueTask.CompletedTask;
    }

    // 注册本插件声明提供的分层标记契约
    private void RegisterDeclaredLayers(IPluginContext context)
    {
        var layer = new LayerService();

        if (Descriptor.ProvidedServices.Contains(typeof(ILowerLayer)))
        {
            context.Services.Register<ILowerLayer>(layer);
        }

        if (Descriptor.ProvidedServices.Contains(typeof(IMiddleLayer)))
        {
            context.Services.Register<IMiddleLayer>(layer);
        }
    }
}
