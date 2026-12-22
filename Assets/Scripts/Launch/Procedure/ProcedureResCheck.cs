using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;

public class ProcedureResCheck : ProcedureBase
{
    private const float InitProgress = .25f;
    private const float CheckProgress = .3f;
    private const float UpdateProgress = .35f;
    private const float DownloadStart = .4f;
    private const float DownloadEnd = .85f;

    private readonly IReadOnlyList<string> _downloadKeys = LaunchConfig.GetDownloadKeys(includeDlls: !UnityEngine.Application.isEditor);

    private LaunchPanel _loginPanel;
    private LaunchDialog _retryDialog;
    private string _totalSizeText;

    public override void OnEnter()
    {
        base.OnEnter();
        _loginPanel = _fsm.GetData<LaunchPanel>(LaunchConfig.LaunchPanelKey);
        InitAsync().Forget();
    }

    public override void OnExit()
    {
        if (_retryDialog)
            _retryDialog.Close();
        _retryDialog = null;
        _loginPanel = null;
        base.OnExit();
    }

    private async UniTask InitAsync()
    {
        _loginPanel.SetTip(LaunchConfig.TipInitializingResources, InitProgress);
        try
        {
            await AddressableHelper.InitializeAsync();
        }
        catch (Exception error)
        {
            // 初始化失败时可能没有可用的资源定位器，重复初始化无法可靠恢复。
            Log.Warning("启动资源初始化失败", error);
            _loginPanel.SetTip(LaunchConfig.TipStartupFailed, 0);
            return;
        }

        await CheckCatalogAsync();
    }

    private async UniTask CheckCatalogAsync()
    {
        _loginPanel.SetTip(LaunchConfig.TipCheckingResources, CheckProgress);
        List<string> catalogs = null;
        try
        {
            catalogs = await AddressableHelper.CheckCatalogsAsync(LaunchConfig.AllowCachedStartup);
            if (catalogs is { Count: > 0 })
            {
                _loginPanel.SetTip(LaunchConfig.TipUpdatingCatalog, UpdateProgress);
                await AddressableHelper.UpdateCatalogsAsync(catalogs);
            }
        }
        catch (Exception error)
        {
            Log.Warning("启动资源检查失败", error);
            string message = catalogs is { Count: > 0 }
                ? LaunchConfig.TipCatalogUpdateFailed
                : LaunchConfig.TipCatalogFailed;
            ShowRetry(message, CheckCatalogAsync);
            return;
        }

        if (catalogs == null)
        {
            EnterLoadDll();
            return;
        }

        await DownloadAsync();
    }

    private async UniTask DownloadAsync()
    {
        try
        {
            _loginPanel.SetTip(LaunchConfig.TipPreparingDownload, DownloadStart);
            await AddressableHelper.DownloadAsync(_downloadKeys, OnDownloadProgress);
        }
        catch (Exception error)
        {
            Log.Warning("启动资源下载失败", error);
            // 目录缺少下载入口时，重试下载同一批资源无法恢复。
            if (error is KeyNotFoundException)
                ShowRetry(LaunchConfig.TipCatalogFailed, CheckCatalogAsync);
            else
                ShowRetry(LaunchConfig.TipDownloadFailed, DownloadAsync);
            return;
        }

        EnterLoadDll();
    }

    private void EnterLoadDll()
    {
        _loginPanel.SetTip(LaunchConfig.TipLoadingGame, DownloadEnd);
        ChangeTo<ProcedureLoadDll>();
    }

    private void ShowRetry(string message, Func<UniTask> retry)
    {
        _retryDialog = LaunchDialog.Show(message, () =>
        {
            _retryDialog = null;
            retry().Forget();
        });

        if (!_retryDialog)
            _loginPanel.SetTip(LaunchConfig.TipStartupFailed, 0);
    }

    private void OnDownloadProgress(long done, long total)
    {
        if (total <= 0)
            return;

        if (done == 0)
            _totalSizeText = FileUtil.GetFileLength(total);
        int percent = (int)(done * 100d / total);
        string tip = string.Format(LaunchConfig.TipDownloadHome, percent, FileUtil.GetFileLength(done), _totalSizeText);
        float progress = DownloadStart + (DownloadEnd - DownloadStart) * (float)((double)done / total);
        // 起点和终点立即显示，避免重试时残留上次进度，或切换提示时进度条还没走完。
        if (done == 0 || done == total)
            _loginPanel.SetTipImmediate(tip, progress);
        else
            _loginPanel.SetTip(tip, progress);
    }
}
