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

    public static async UniTask InitializeAsync()
    {
        var operation = Addressables.InitializeAsync(false);
        try { await WaitAsync(operation); }
        finally { Release(operation); }
    }

    /// <summary>成功时返回待更新列表。仅在检查全部失败且允许离线启动时返回 null。</summary>
    public static async UniTask<List<string>> CheckCatalogsAsync(bool allowOffline)
    {
        var check = Addressables.CheckForCatalogUpdates(false);
        try
        {
            await WaitAsync(check);
            return check.Result ?? throw new InvalidOperationException("Catalog 检查结果为空");
        }
        catch (Exception error) when (allowOffline && check.IsValid() && check.Status == AsyncOperationStatus.Failed && check.Result == null)
        {
            Log.Warning("Catalog 检查失败，尝试使用已缓存的启动资源", error);
            return null;
        }
        finally { Release(check); }
    }

    public static async UniTask UpdateCatalogsAsync(IEnumerable<string> catalogs)
    {
        var update = Addressables.UpdateCatalogs(catalogs, false);
        try { await WaitAsync(update); }
        finally { Release(update); }
    }

    public static async UniTask DownloadAsync(IReadOnlyList<string> keys,
        Action<long, long> onProgress, CancellationToken token, bool cacheOnly = false)
    {
        token.ThrowIfCancellationRequested();
        var locations = new List<IResourceLocation>();
        foreach (string key in keys)
        {
            token.ThrowIfCancellationRequested();
            var lookup = Addressables.LoadResourceLocationsAsync(key);
            try
            {
                await WaitAsync(lookup, token);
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
            await WaitAsync(size, token);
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
            await WaitAsync(download, token, totalBytes, onProgress);
            onProgress?.Invoke(totalBytes, totalBytes);
        }
        finally { Release(download); }
    }

    private static async UniTask WaitAsync(AsyncOperationHandle operation, CancellationToken token = default,
        long totalBytes = 0, Action<long, long> onProgress = null)
    {
        onProgress?.Invoke(0, totalBytes);
        double nextSample = 0;
        long reportedBytes = 0;
        while (!operation.IsDone)
        {
            token.ThrowIfCancellationRequested();
            if (onProgress != null && Time.realtimeSinceStartupAsDouble >= nextSample)
            {
                // GetDownloadStatus 会分配集合，且 Bundle 自动重试时下载量可能回退。
                nextSample = Time.realtimeSinceStartupAsDouble + ProgressInterval;
                long done = operation.GetDownloadStatus().DownloadedBytes;
                if (done > reportedBytes && done < totalBytes)
                {
                    reportedBytes = done;
                    onProgress(done, totalBytes);
                }
            }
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

        // 取消业务等待后，底层下载仍可能在运行。
        if (operation.IsDone)
            Addressables.Release(operation);
        else
            operation.ReleaseHandleOnCompletion();
    }
}
