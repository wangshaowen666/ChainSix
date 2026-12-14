using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;

public static class AddressableHelper
{
    private const double ProgressInterval = .1;
    private static AsyncOperationHandle s_pending;

    public static async UniTask InitializeAsync(int timeoutSeconds, CancellationToken token)
    {
        await WaitForIdleAsync(timeoutSeconds, token);
        var operation = Addressables.InitializeAsync(false);
        try { await WaitAsync(operation, timeoutSeconds, token); }
        finally { Release(operation); }
    }

    /// <summary>成功时返回待更新列表。仅在检查全部失败且允许离线启动时返回 null。</summary>
    public static async UniTask<List<string>> CheckCatalogsAsync(bool allowOffline, int timeoutSeconds, CancellationToken token)
    {
        await WaitForIdleAsync(timeoutSeconds, token);
        var check = Addressables.CheckForCatalogUpdates(false);
        try
        {
            await WaitAsync(check, timeoutSeconds, token);
            return check.Result ?? throw new InvalidOperationException("Catalog 检查结果为空");
        }
        catch (Exception error) when (allowOffline && !token.IsCancellationRequested && check.IsValid() &&
                                      check.Status == AsyncOperationStatus.Failed && check.Result == null)
        {
            Log.Warning("Catalog 检查失败，尝试使用已缓存的启动资源", error);
            return null;
        }
        finally { Release(check); }
    }

    public static async UniTask UpdateCatalogsAsync(IEnumerable<string> catalogs, int timeoutSeconds, CancellationToken token)
    {
        await WaitForIdleAsync(timeoutSeconds, token);
        var update = Addressables.UpdateCatalogs(catalogs, false);
        try { await WaitAsync(update, timeoutSeconds, token); }
        finally { Release(update); }
    }

    public static async UniTask DownloadAsync(IReadOnlyList<string> keys, int stallTimeoutSeconds,
        Action<long, long> onProgress, CancellationToken token, bool cacheOnly = false)
    {
        await WaitForIdleAsync(stallTimeoutSeconds, token);
        var locations = new List<IResourceLocation>();
        foreach (string key in keys)
        {
            token.ThrowIfCancellationRequested();
            var lookup = Addressables.LoadResourceLocationsAsync(key);
            try
            {
                await WaitAsync(lookup, stallTimeoutSeconds, token);
                if (lookup.Result.Count == 0)
                    throw new KeyNotFoundException($"Catalog 缺少下载入口 {key}");
                locations.AddRange(lookup.Result);
            }
            finally { Release(lookup); }
        }

        var size = Addressables.GetDownloadSizeAsync(locations);
        long totalBytes;
        try
        {
            await WaitAsync(size, stallTimeoutSeconds, token);
            totalBytes = size.Result;
        }
        finally { Release(size); }

        if (totalBytes == 0)
            return;
        if (cacheOnly)
            throw new InvalidOperationException($"启动资源缓存不完整，仍需下载 {totalBytes} 字节");

        token.ThrowIfCancellationRequested();
        var download = Addressables.DownloadDependenciesAsync(locations);
        try
        {
            await WaitAsync(download, stallTimeoutSeconds, token, totalBytes, onProgress);
            onProgress?.Invoke(totalBytes, totalBytes);
        }
        finally { Release(download); }
    }

    // Addressables 请求不能随业务等待一起取消，重试前需等旧请求结束并释放句柄。
    private static async UniTask WaitForIdleAsync(int timeoutSeconds, CancellationToken token)
    {
        double deadline = Time.realtimeSinceStartupAsDouble + timeoutSeconds;
        while (s_pending.IsValid())
        {
            token.ThrowIfCancellationRequested();
            if (Time.realtimeSinceStartupAsDouble >= deadline)
                throw new TimeoutException("上一次资源请求尚未结束");
            await UniTask.Yield();
        }
        token.ThrowIfCancellationRequested();
    }

    private static async UniTask WaitAsync(AsyncOperationHandle operation, int timeoutSeconds, CancellationToken token,
        long totalBytes = 0, Action<long, long> onProgress = null)
    {
        s_pending = operation;
        if (totalBytes > 0)
            onProgress?.Invoke(0, totalBytes);
        double deadline = Time.realtimeSinceStartupAsDouble + timeoutSeconds;
        double nextSample = 0;
        long lastBytes = 0, reportedBytes = 0;
        while (!operation.IsDone)
        {
            token.ThrowIfCancellationRequested();
            double now = Time.realtimeSinceStartupAsDouble;
            if (totalBytes > 0 && now >= nextSample)
            {
                // GetDownloadStatus 每次会分配集合。Bundle 重试时字节数可能回退，进展和显示分开判断。
                nextSample = now + ProgressInterval;
                long done = operation.GetDownloadStatus().DownloadedBytes;
                if (done > lastBytes)
                    deadline = now + timeoutSeconds;
                lastBytes = done;
                if (done > reportedBytes && done < totalBytes)
                {
                    reportedBytes = done;
                    onProgress?.Invoke(done, totalBytes);
                }
            }
            if (now >= deadline)
                throw new TimeoutException($"资源请求连续 {timeoutSeconds} 秒无进展: {operation.DebugName}");
            await UniTask.Yield();
        }

        token.ThrowIfCancellationRequested();
        if (operation.Status != AsyncOperationStatus.Succeeded)
            throw operation.OperationException ?? new InvalidOperationException($"资源请求失败: {operation.DebugName}");
    }

    private static void Release(AsyncOperationHandle operation)
    {
        if (!operation.IsValid())
            return;
        if (!operation.IsDone)
        {
            operation.Completed += Release;
            return;
        }
        if (s_pending.Equals(operation))
            s_pending = default;
        Addressables.Release(operation);
    }
}
