using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;

public class ProcedureResCheckAA : ProcedureBase
{
    public static readonly IReadOnlyList<string> HomeDownloadKeys = Array.AsReadOnly(new[]
    {
        "Main", "MainPanel", "LoadingPanel", LaunchConfig.GlobalTablesLabel
    });

    private readonly AddressableHelper _helper = new AddressableHelper();
    private LaunchPanel _loginPanel;

    public override void OnEnter()
    {
        base.OnEnter();
        _loginPanel = _fsm.GetData<LaunchPanel>(LaunchConfig.LaunchPanel);
        StartDownload();
    }

    private void StartDownload() => PrepareHomeAsync().Forget();

    private async UniTask PrepareHomeAsync()
    {
        try
        {
            _loginPanel.SetTip("正在检查资源版本...", .3f);
            using (var initialize = new CancellationTokenSource())
            using (initialize.CancelAfterSlim(TimeSpan.FromSeconds(15), DelayType.Realtime))
                await _helper.InitializeAsync(initialize.Token);

            using (var catalog = new CancellationTokenSource())
            using (catalog.CancelAfterSlim(TimeSpan.FromSeconds(15), DelayType.Realtime))
            {
                try { await _helper.UpdateCatalog(catalog.Token); }
                catch (Exception error) { Log.Warning("使用现有 Catalog 继续检查大厅资源", error); }
            }

#if UNITY_EDITOR
            var keys = HomeDownloadKeys;
#else
            var keys = new[] { LaunchConfig.HotEntryAddress }.Concat(LaunchConfig.AotAssemblies).Concat(HomeDownloadKeys).ToArray();
#endif
            using var download = new CancellationTokenSource();
            using var timeout = download.CancelAfterSlim(TimeSpan.FromSeconds(90), DelayType.Realtime);
            await ContentDownloader.DownloadAsync(keys, (done, total) =>
            {
                float progress = total > 0 ? (float)(done / (double)total) : 1f;
                _loginPanel.SetTip($"正在下载大厅资源 {progress:P0}", .3f + .55f * progress);
            }, download.Token);
            ChangeTo<ProcedureLoadDll>();
        }
        catch (Exception error)
        {
            Log.Warning("大厅资源准备失败", error);
            LaunchDialog.Show("大厅资源加载失败，请重试。", StartDownload);
        }
    }
}
