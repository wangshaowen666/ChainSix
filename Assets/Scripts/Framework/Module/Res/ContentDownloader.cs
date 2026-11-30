using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;

public static class ContentDownloader
{
    public static async UniTask DownloadAsync(IReadOnlyList<string> keys, Action<long, long> onProgress = null,
        CancellationToken cancellationToken = default)
    {
        var locations = new List<IResourceLocation>();
        foreach (string key in keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var lookup = Addressables.LoadResourceLocationsAsync(key);
            try
            {
                await WaitAsync(lookup, cancellationToken);
                if (lookup.Result.Count == 0)
                    throw new InvalidOperationException($"Catalog 缺少下载入口 {key}");
                locations.AddRange(lookup.Result);
            }
            finally { Addressables.Release(lookup); }
        }

        var size = Addressables.GetDownloadSizeAsync(locations);
        long totalBytes;
        try
        {
            await WaitAsync(size, cancellationToken);
            totalBytes = size.Result;
        }
        finally { Addressables.Release(size); }

        onProgress?.Invoke(0, totalBytes);
        if (totalBytes == 0)
            return;

        var download = Addressables.DownloadDependenciesAsync(locations);
        try
        {
            while (!download.IsDone)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var status = download.GetDownloadStatus();
                onProgress?.Invoke(status.DownloadedBytes, status.TotalBytes);
                await UniTask.Yield();
            }
            await WaitAsync(download, cancellationToken);
            onProgress?.Invoke(totalBytes, totalBytes);
        }
        finally { Addressables.Release(download); }
    }

    private static async UniTask WaitAsync(AsyncOperationHandle operation, CancellationToken cancellationToken)
    {
        while (!operation.IsDone)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await UniTask.Yield();
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (operation.Status != AsyncOperationStatus.Succeeded)
            throw operation.OperationException ?? new InvalidOperationException("资源下载操作失败");
    }
}
