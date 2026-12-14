/*--------------------------------------------------------------
 * File: TimerMgr.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/05/22 16:09:58
 *--------------------------------------------------------------
 */

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

/// <summary>在 Unity 主线程创建和停止计时器，回调由 PlayerLoop 调用。</summary>
public class TimerMgr : ManagerBase
{
    public readonly struct TimerHandle
    {
        internal CancellationTokenSource Source { get; }

        internal TimerHandle(CancellationTokenSource source)
        {
            Source = source;
        }
    }

    private readonly HashSet<CancellationTokenSource> _activeTimers = new();

    public TimerHandle StartDelay(int delayMs, Action action,
        CancellationToken linkedToken = default, bool ignoreTimeScale = false)
    {
        return StartTimer(delayMs, action, 1, false, linkedToken, ignoreTimeScale, inFrames: false);
    }

    public TimerHandle StartSecondDelay(float delaySd, Action action,
        CancellationToken linkedToken = default, bool ignoreTimeScale = false)
    {
        float delayMs = delaySd * 1000f;
        if (float.IsNaN(delayMs) || delayMs < 0 || (double)delayMs > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(delaySd));

        return StartDelay((int)delayMs, action, linkedToken, ignoreTimeScale);
    }

    public TimerHandle StartFrameDelay(int delayFrame, Action action, CancellationToken linkedToken = default)
    {
        return StartTimer(delayFrame, action, 1, false, linkedToken, ignoreTimeScale: false, inFrames: true);
    }

    /// <param name="repeatCount">执行次数，-1 表示无限次，立即执行计入次数。</param>
    public TimerHandle StartRepeat(int intervalMs, Action action, int repeatCount = -1,
        bool isImmediately = false, CancellationToken linkedToken = default, bool ignoreTimeScale = false)
    {
        return StartTimer(intervalMs, action, repeatCount, isImmediately, linkedToken, ignoreTimeScale, inFrames: false);
    }

    /// <param name="repeatCount">执行次数，-1 表示无限次，立即执行计入次数。</param>
    public TimerHandle StartFrameRepeat(int intervalFrame, Action action, int repeatCount = -1,
        bool isImmediately = false, CancellationToken linkedToken = default)
    {
        return StartTimer(intervalFrame, action, repeatCount, isImmediately, linkedToken, ignoreTimeScale: false, inFrames: true);
    }

    public void Stop(TimerHandle handle)
    {
        var source = handle.Source;
        if (source == null)
            return;

        EnsureMainThread();
        if (_activeTimers.Remove(source))
            Cancel(source);
    }

    public void StopAll()
    {
        EnsureMainThread();
        if (_activeTimers.Count == 0)
            return;

        var timers = new List<CancellationTokenSource>(_activeTimers);
        _activeTimers.Clear();
        foreach (var source in timers)
            Cancel(source);
    }

    private TimerHandle StartTimer(int interval, Action action, int repeatCount, bool isImmediately,
        CancellationToken linkedToken, bool ignoreTimeScale, bool inFrames)
    {
        EnsureMainThread();
        if (action == null)
            throw new ArgumentNullException(nameof(action));
        if (interval < 0)
            throw new ArgumentOutOfRangeException(nameof(interval));
        if (repeatCount < -1)
            throw new ArgumentOutOfRangeException(nameof(repeatCount));
        if (repeatCount == 0 || linkedToken.IsCancellationRequested)
            return default;

        var source = linkedToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(linkedToken)
            : new CancellationTokenSource();
        _activeTimers.Add(source);
        RunTimer(source, interval, action, repeatCount, isImmediately, ignoreTimeScale, inFrames).Forget();
        return new TimerHandle(source);
    }

    private async UniTaskVoid RunTimer(CancellationTokenSource source, int interval, Action action,
        int repeatCount, bool isImmediately, bool ignoreTimeScale, bool inFrames)
    {
        var token = source.Token;
        try
        {
            bool waitBeforeCallback = !isImmediately;
            while (repeatCount != 0 && !token.IsCancellationRequested)
            {
                if (waitBeforeCallback)
                {
                    if (inFrames)
                        await UniTask.DelayFrame(interval, cancellationToken: token);
                    else
                        await UniTask.Delay(interval, ignoreTimeScale, cancellationToken: token);
                }

                if (token.IsCancellationRequested)
                    break;

                action();
                if (repeatCount > 0)
                    repeatCount--;
                waitBeforeCallback = true;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            Log.Error("定时器执行异常", error);
        }
        finally
        {
            // 等等待项结束后再释放取消源，开始和停止入口都走同一个清理点。
            _activeTimers.Remove(source);
            source.Dispose();
        }
    }

    private static void Cancel(CancellationTokenSource source)
    {
        try
        {
            source.Cancel();
        }
        catch (Exception error)
        {
            Log.Error("定时器取消异常", error);
        }
    }

    private static void EnsureMainThread()
    {
        if (!PlayerLoopHelper.IsMainThread)
            throw new InvalidOperationException("TimerMgr 只能在 Unity 主线程创建和停止计时器");
    }
}
