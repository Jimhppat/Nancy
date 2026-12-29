namespace Nancy.Core.Domain.Aging;

// 产品老化状态流转守卫与终态判断
public static class AgingStateExtensions
{
    // 校验老化状态是否允许跳转至目标状态
    public static bool CanTransitionTo(this AgingState current, AgingState next) =>
        (current, next) switch
        {
            (AgingState.Pending, AgingState.Running) => true,
            (AgingState.Pending, AgingState.Aborted) => true,
            (AgingState.Running, AgingState.Passed) => true,
            (AgingState.Running, AgingState.Failed) => true,
            (AgingState.Running, AgingState.DeviceFault) => true,
            (AgingState.Running, AgingState.Aborted) => true,
            _ => false
        };

    // 判断是否已进入不可逆的老化终态
    public static bool IsTerminal(this AgingState state) =>
        state is AgingState.Passed
            or AgingState.Failed
            or AgingState.DeviceFault
            or AgingState.Aborted;
}
