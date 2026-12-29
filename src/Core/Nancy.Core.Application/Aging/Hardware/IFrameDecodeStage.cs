using Nancy.Core.Application.Aging.Models;

namespace Nancy.Core.Application.Aging.Hardware;

// 原始帧零分配解码为采样点的抽象管道段
public interface IFrameDecodeStage<TRawFrame>
    where TRawFrame : allows ref struct
{
    // 解码原始帧写入目标切片并返回有效点数
    int Decode(scoped in TRawFrame rawFrame, Span<AgingSamplePoint> destination);
}
