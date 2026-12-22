/*--------------------------------------------------------------
 * File: ProcedureLoadDll.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/01/05 14:10:17
 *--------------------------------------------------------------
 */

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Cysharp.Threading.Tasks;
using HybridCLR;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

public class ProcedureLoadDll : ProcedureBase
{
    public override void OnEnter()
    {
        base.OnEnter();
#if !UNITY_EDITOR
        AsyncRun().Forget();
#else
        // Editor下无需加载，直接查找获得HotUpdate程序集
        string assemblyName = Path.GetFileNameWithoutExtension(LaunchConfig.HotDlls[0]);
        Assembly hotEntryAss = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == assemblyName);
        StartHotUpdate(hotEntryAss);
#endif
    }

#if !UNITY_EDITOR
    private async UniTaskVoid AsyncRun()
    {
        try
        {
            // 热更入口可能立即使用 AOT 泛型，先完成补充元数据。
            await ReplenishMeta();
            var hotDlls = LaunchConfig.HotDlls;
            var hotEntryAss = Assembly.Load(await LoadDllBytes(hotDlls[0]));
            for (int i = 1; i < hotDlls.Count; i++)
                Assembly.Load(await LoadDllBytes(hotDlls[i]));

            StartHotUpdate(hotEntryAss);
        }
        catch (Exception e)
        {
            // 反射调用会包一层 TargetInvocationException，剥开打出真实异常
            var inner = e;
            while (inner is TargetInvocationException && inner.InnerException != null)
                inner = inner.InnerException;
            Log.Error("加载热更DLL出错:", inner.GetType().Name, inner.Message, "\n", inner.StackTrace);
            _fsm.GetData<LaunchPanel>(LaunchConfig.LaunchPanelKey)?.SetTip(LaunchConfig.TipStartupFailed, 0);
        }
    }

    private async UniTask ReplenishMeta()
    {
        for (int i = 0; i < LaunchConfig.AotDlls.Count; i++)
        {
            string assembly = LaunchConfig.AotDlls[i];
            var bytes = await LoadDllBytes(assembly);
            var status = RuntimeApi.LoadMetadataForAOTAssembly(bytes, HomologousImageMode.SuperSet);
            if (status != LoadImageErrorCode.OK)
                throw new InvalidOperationException($"AOT 元数据加载失败 {assembly}: {status}");
        }
    }
#endif

    private void StartHotUpdate(Assembly hotEntryAss)
    {
        if (hotEntryAss == null)
        {
            Log.Error($"热更入口程序集{LaunchConfig.HotDlls[0]} 找不到");
            return;
        }

        Type type = hotEntryAss.GetType(LaunchConfig.HotEntryClass);
        if (type == null)
        {
            Log.Error("未找到启动类 ", LaunchConfig.HotEntryClass);
            return;
        }
        type.GetMethod(LaunchConfig.HotEntryMethod)?.Invoke(null, null);
    }

    private async UniTask<byte[]> LoadDllBytes(string key)
    {
        var handle = Addressables.LoadAssetAsync<TextAsset>(key);
        try
        {
            await handle;
            if (handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null)
                throw new InvalidOperationException($"程序集加载失败 {key}", handle.OperationException);
            return handle.Result.bytes;
        }
        finally { Addressables.Release(handle); }
    }
}
