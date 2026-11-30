using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

public class AddressableHelper
{
    public async UniTask InitializeAsync(CancellationToken cancellationToken)
    {
        var operation = Addressables.InitializeAsync(false);
        try { await WaitAsync(operation, cancellationToken); }
        finally { Addressables.Release(operation); }
    }

    public async UniTask UpdateCatalog(CancellationToken cancellationToken)
    {
        var check = Addressables.CheckForCatalogUpdates(false);
        try
        {
            await WaitAsync(check, cancellationToken);
            if (check.Result.Count == 0)
                return;

            var update = Addressables.UpdateCatalogs(check.Result, false);
            try { await WaitAsync(update, cancellationToken); }
            finally { Addressables.Release(update); }
        }
        finally { Addressables.Release(check); }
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
            throw operation.OperationException ?? new InvalidOperationException("Catalog 操作失败");
    }
}
