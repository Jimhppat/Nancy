using System.Runtime.ExceptionServices;

namespace Nancy.Core.Kernel.Plugins;

// 生命周期操作所收集异常的统一抛出器
internal static class LifecycleErrors
{
    // 保留原始堆栈抛出单异常或聚合异常
    public static void ThrowIfAny(IReadOnlyList<Exception> errors)
    {
        if (errors.Count == 0)
        {
            return;
        }

        if (errors.Count == 1)
        {
            ExceptionDispatchInfo.Capture(errors[0]).Throw();
        }

        throw new AggregateException(errors);
    }
}
