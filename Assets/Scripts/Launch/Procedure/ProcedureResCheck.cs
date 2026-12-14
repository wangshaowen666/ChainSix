using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

public class ProcedureResCheck : ProcedureBase
{
    private const float DownloadStart = .3f;
    private const float DownloadEnd = .85f;

    private enum Step { Initialize, CheckCatalog, UpdateCatalog, Download }

    private LaunchPanel _loginPanel;
    private LaunchDialog _retryDialog;
    private CancellationTokenSource _attempt;
    private string _totalSizeText;

    public override void OnEnter()
    {
        base.OnEnter();
        if (_attempt != null || _retryDialog)
            return;
        _loginPanel = _fsm.GetData<LaunchPanel>(LaunchConfig.LaunchPanel);
        StartFrom(Step.Initialize);
    }

    public override void OnExit()
    {
        _attempt?.Cancel();
        _attempt = null;
        if (_retryDialog)
            _retryDialog.Close();
        _retryDialog = null;
        _loginPanel = null;
        base.OnExit();
    }

    private void StartFrom(Step step)
    {
        if (_attempt != null || _fsm.CurState != this || !_loginPanel)
            return;

        PrepareHomeAsync(step).Forget();
    }

    private async UniTask PrepareHomeAsync(Step step)
    {
        using var attempt = new CancellationTokenSource();
        _attempt = attempt;
        var token = attempt.Token;
        try
        {
            if (step != Step.Download)
                _loginPanel.SetTip(LaunchConfig.TipCheckingResources, DownloadStart);
            if (step == Step.Initialize)
            {
                await AddressableHelper.InitializeAsync(LaunchConfig.InitializeTimeoutSeconds, token);
                step = Step.CheckCatalog;
            }

            bool cacheOnly = false;
            if (step != Step.Download)
            {
                // 已发现更新后，重试时重新检查目录，不能因为再次断网退回旧版本。
                bool allowOffline = step == Step.CheckCatalog && LaunchConfig.AllowCachedStartup;
                var catalogs = await AddressableHelper.CheckCatalogsAsync(allowOffline, LaunchConfig.CatalogTimeoutSeconds, token);
                cacheOnly = catalogs == null;
                if (!cacheOnly && catalogs.Count > 0)
                {
                    step = Step.UpdateCatalog;
                    _loginPanel.SetTip(LaunchConfig.TipUpdatingCatalog, DownloadStart);
                    await AddressableHelper.UpdateCatalogsAsync(catalogs, LaunchConfig.CatalogTimeoutSeconds, token);
                }
            }

            // 离线缓存不全时需要重查目录，避免用过期的地址补下载。
            if (!cacheOnly)
                step = Step.Download;
            _loginPanel.SetTip(cacheOnly ? LaunchConfig.TipCheckingCache : LaunchConfig.TipPreparingDownload, DownloadStart);
#if UNITY_EDITOR
            var keys = LaunchConfig.HomeDownloadKeys;
#else
            var keys = LaunchConfig.PlayerDownloadKeys;
#endif
            await AddressableHelper.DownloadAsync(keys, LaunchConfig.DownloadStallTimeoutSeconds, OnDownloadProgress, token, cacheOnly);
            token.ThrowIfCancellationRequested();
        }
        catch (Exception error)
        {
            if (token.IsCancellationRequested || _fsm.CurState != this)
                return;

            Log.Warning("启动资源准备失败", step, error);
            if (step == Step.Initialize && !(error is TimeoutException))
            {
                // 初始化失败后 Addressables 可能已标记为启动过且没有可用的 Locator。
                _loginPanel.SetTip(LaunchConfig.TipStartupFailed, 0);
                return;
            }

            // 地址缺失时重新获取目录，单独重下同一批资源无法修复。
            if (step == Step.Download && error is KeyNotFoundException)
                step = Step.CheckCatalog;

            string message = step switch
            {
                Step.Initialize => LaunchConfig.TipInitializationTimeout,
                Step.CheckCatalog => LaunchConfig.TipCatalogFailed,
                Step.UpdateCatalog => LaunchConfig.TipCatalogUpdateFailed,
                _ => error is TimeoutException ? LaunchConfig.TipDownloadStalled : LaunchConfig.TipDownloadFailed
            };
            _retryDialog = LaunchDialog.Show(message, () =>
            {
                _retryDialog = null;
                StartFrom(step);
            });
            return;
        }
        finally
        {
            if (_attempt == attempt)
                _attempt = null;
        }

        if (_fsm.CurState != this || !_loginPanel)
            return;
        _loginPanel.SetTip(LaunchConfig.TipLoadingGame, DownloadEnd);
        ChangeTo<ProcedureLoadDll>();
    }

    private void OnDownloadProgress(long done, long total)
    {
        if (total <= 0 || !_loginPanel)
            return;

        if (done == 0)
            _totalSizeText = FileUtil.GetFileLength(total);
        int percent = (int)(done * 100d / total);
        string tip = string.Format(LaunchConfig.TipDownloadHome, percent, FileUtil.GetFileLength(done), _totalSizeText);
        float progress = DownloadStart + (DownloadEnd - DownloadStart) * (float)((double)done / total);
        if (done == 0 || done == total)
            _loginPanel.SetTipImmediate(tip, progress);
        else
            _loginPanel.SetTip(tip, progress);
    }
}
