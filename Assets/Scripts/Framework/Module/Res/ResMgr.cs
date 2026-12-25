/*--------------------------------------------------------------
 * File: ResMgr.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2025/09/01 10:55:17
 *--------------------------------------------------------------
 */

using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public class ResMgr : ManagerBase
{
    // 一个地址或标签只持有一份底层句柄，引用数覆盖所有使用者，包括对象池中的闲置实例。
    private sealed class ResEntry
    {
        public Type ResultType;
        public AsyncOperationHandle Handle;
        public int RefCount = 1;
        public object Result;
        // 仅在并发请求时创建，让后续请求共享加载结果，避免失败时访问已释放的句柄。
        public UniTaskCompletionSource<object> LoadCompletion;
    }

    private readonly Dictionary<string, ResEntry> _resMap = new();

    public bool Exists<T>(string key) where T : Object
    {
        if (string.IsNullOrEmpty(key)) return false;
        foreach (var locator in Addressables.ResourceLocators)
            if (locator.Locate(key, typeof(T), out var locations) && locations.Count > 0)
                return true;
        return false;
    }

    /// <summary>成功后每次获取都需要配对 Unload(key)，失败返回 null。</summary>
    public UniTask<T> LoadAsync<T>(string key) where T : Object
        => AcquireAsync<T>(key, static address => Addressables.LoadAssetAsync<T>(address));

    /// <summary>同一标签共享一组资源，调用方只读使用，成功后配对 Unload(label)。</summary>
    public UniTask<IList<T>> LoadAssetsByLabelAsync<T>(string label) where T : Object
        => AcquireAsync<IList<T>>(label, static key => Addressables.LoadAssetsAsync<T>(key, null, false));

    private async UniTask<TResult> AcquireAsync<TResult>(string key,
        Func<string, AsyncOperationHandle<TResult>> load) where TResult : class
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            Log.Error("资源地址或标签不能为空");
            return null;
        }

        if (_resMap.TryGetValue(key, out var entry))
        {
            if (entry.ResultType != typeof(TResult))
            {
                Log.Error($"资源加载类型冲突: {key}，已有 {entry.ResultType}，请求 {typeof(TResult)}");
#if STATS_ON && UNITY_EDITOR
                GetStats(key).Failures++;
#endif
                return null;
            }

            // 唤醒等待者时可能同步执行 Unload，必须提前为每个等待者预留引用。
            entry.RefCount++;
            if (entry.Result == null)
            {
                entry.LoadCompletion ??= new UniTaskCompletionSource<object>();
                return (TResult)await entry.LoadCompletion.Task;
            }
#if STATS_ON && UNITY_EDITOR
            RecordGets(key, 1, entry.RefCount);
#endif
            return (TResult)entry.Result;
        }

        entry = new ResEntry { ResultType = typeof(TResult) };
        _resMap.Add(key, entry);
        try
        {
            var handle = load(key);
            entry.Handle = handle;
            await AddressableHelper.WaitAsync(handle);
            entry.Result = handle.Result ?? throw new InvalidOperationException($"资源加载结果为空: {key}");
        }
        catch (Exception error)
        {
            _resMap.Remove(key);
#if STATS_ON && UNITY_EDITOR
            GetStats(key).Failures += entry.RefCount;
#endif
            Log.Error($"资源加载失败: {key}", error);
            AddressableHelper.Release(entry.Handle);
            entry.LoadCompletion?.TrySetResult(null);
            return null;
        }

#if STATS_ON && UNITY_EDITOR
        RecordGets(key, entry.RefCount, entry.RefCount);
#endif
        entry.LoadCompletion?.TrySetResult(entry.Result);
        entry.LoadCompletion = null;
        return (TResult)entry.Result;
    }

    public void Unload(string key)
    {
        if (string.IsNullOrEmpty(key) || !_resMap.TryGetValue(key, out var entry) || entry.Result == null)
        {
            Log.Error("资源未成功加载或已释放", key);
            return;
        }
#if STATS_ON && UNITY_EDITOR
        GetStats(key).Releases++;
#endif
        if (--entry.RefCount > 0) return;
        _resMap.Remove(key);
        AddressableHelper.Release(entry.Handle);
    }

    public async UniTask<bool> LoadSceneAsync(string sceneName, Action<float> onProgress = null)
    {
        AsyncOperationHandle handle = default;
        try
        {
            handle = Addressables.LoadSceneAsync(sceneName, LoadSceneMode.Single);
            while (!handle.IsDone)
            {
                ReportProgress(handle.PercentComplete);
                await UniTask.Yield();
            }
            await AddressableHelper.WaitAsync(handle);
            ReportProgress(1f);
            return true;
        }
        catch (Exception error)
        {
            Log.Error("场景加载失败", sceneName, error);
            AddressableHelper.Release(handle);
            return false;
        }

        // 进度 UI 失效时场景仍会切换，不能让流程误判失败并重复加载。
        void ReportProgress(float progress)
        {
            try { onProgress?.Invoke(progress); }
            catch (Exception error)
            {
                onProgress = null;
                Log.Warning("场景进度回调异常", sceneName, error);
            }
        }
    }

#if STATS_ON && UNITY_EDITOR
    private sealed class ResStats
    {
        public int Peak;
        public long Gets;
        public long Releases;
        public long Failures;
    }

    private readonly Dictionary<string, ResStats> _statsMap = new();

    public override void OnInit()
    {
        base.OnInit();
        Application.quitting -= CheckLeaks;
        Application.quitting += CheckLeaks;
    }

    private void CheckLeaks()
    {
        foreach (var pair in _resMap)
        {
            if (pair.Value.Result == null)
                Log.Warning($"退出时资源仍在加载: {pair.Key}");
            else
                Log.Warning($"退出时资源仍被持有: {pair.Key}, 当前引用数={pair.Value.RefCount}");
        }
        if (_resMap.Count == 0)
            Log.Info("资源泄漏检测通过，无泄漏资源");
    }

    private ResStats GetStats(string key)
    {
        if (!_statsMap.TryGetValue(key, out var stats))
            _statsMap[key] = stats = new ResStats();
        return stats;
    }

    private void RecordGets(string key, int count, int current)
    {
        var stats = GetStats(key);
        stats.Gets += count;
        stats.Peak = Math.Max(stats.Peak, current);
    }

    public List<string> GetResStats()
    {
        var rows = new List<string>(_statsMap.Count);
        foreach (var pair in _statsMap)
        {
            var stats = pair.Value;
            int current = _resMap.TryGetValue(pair.Key, out var entry) && entry.Result != null ? entry.RefCount : 0;
            rows.Add($"{pair.Key},{current},{stats.Peak},{stats.Gets},{stats.Releases},{stats.Failures}");
        }
        return rows;
    }
#endif
}
