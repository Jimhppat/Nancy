using Nancy.Core.Abstractions.Plugins;
using Nancy.Core.Application.Aging.Ports;

namespace Nancy.Plugins.Storage;

// 装配本地检查点与结果归档的微内核存储插件
public sealed class LocalStoragePlugin : IPlugin
{
    public const string DefaultPluginId = "nancy.aging.storage.local";

    private readonly string _storageDirectory;
    private AtomicFileCheckpointStore? _checkpointStore;
    private JsonLinesResultSinkStore? _resultStore;

    // 绑定本地掉电持久化存储根目录
    public LocalStoragePlugin(string storageDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageDirectory);

        _storageDirectory = storageDirectory;
        Descriptor = new PluginDescriptor(
            DefaultPluginId,
            "Nancy Local Power-Safe Storage",
            new Version(1, 0, 0),
            providedServices: [typeof(IAgingCheckpointPort), typeof(IAgingResultSinkPort)]);
    }

    public PluginDescriptor Descriptor { get; }

    // 初始化存储实例并注册检查点与结果归档端口
    public async Task InitializeAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var checkpointStore = new AtomicFileCheckpointStore(_storageDirectory);
        var resultStore = new JsonLinesResultSinkStore(_storageDirectory);
        await checkpointStore.LoadCheckpointsAsync(cancellationToken).ConfigureAwait(false);

        context.Services.Register<IAgingCheckpointPort>(checkpointStore);
        context.Services.Register<IAgingResultSinkPort>(resultStore);

        _checkpointStore = checkpointStore;
        _resultStore = resultStore;
    }

    // 启动本地存储插件
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    // 停止本地存储插件
    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    // 释放检查点与结果归档存储同步门控资源
    public ValueTask DisposeAsync()
    {
        Interlocked.Exchange(ref _checkpointStore, null)?.Dispose();
        Interlocked.Exchange(ref _resultStore, null)?.Dispose();
        return ValueTask.CompletedTask;
    }
}
