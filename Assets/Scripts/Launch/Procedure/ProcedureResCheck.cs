using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

public class ProcedureResCheck : ProcedureBase
{
    private const float DownloadStart = .3f;
    private const float DownloadEnd = .85f;

    private enum ResCheckStep
    {
        Initialize,
        CheckCatalog,
        RequireOnlineCatalog,
        Download
    }

#if UNITY_EDITOR
    private static IReadOnlyList<string> DownloadKeys => LaunchConfig.HomeDownloadKeys;
#else
    private static IReadOnlyList<string> DownloadKeys => LaunchConfig.PlayerDownloadKeys;
#endif

    private LaunchPanel _loginPanel;
    private LaunchDialog _retryDialog;
    private CancellationTokenSource _attempt;
    private string _totalSizeText;

    public override void OnEnter()
    {
        base.OnEnter();
        if (_retryDialog)
            return;
        _loginPanel = _fsm.GetData<LaunchPanel>(LaunchConfig.LaunchPanel);
        StartFrom(ResCheckStep.Initialize);
    }

    public override void OnExit()
    {
        // 取消不会中止底层初始化或目录请求，保留 _attempt 到 finally，防止重进时重复发起。
        _attempt?.Cancel();
        if (_retryDialog)
            _retryDialog.Close();
        _retryDialog = null;
        _loginPanel = null;
        base.OnExit();
    }

    private void StartFrom(ResCheckStep start)
    {
        if (_attempt != null || _fsm.CurState != this || !_loginPanel)
            return;

        PrepareHomeAsync(start).Forget();
    }

    // 传入的 step 决定从哪一步开始，执行中对它的赋值决定失败后从哪一步重试。
    private async UniTask PrepareHomeAsync(ResCheckStep step)
    {
        using var attempt = new CancellationTokenSource();
        _attempt = attempt;
        var token = attempt.Token;

        try
        {
            bool cacheOnly = false;

            // 下载失败前已确认过目录，重试时只需重算剩余下载量。其他入口都要先检查目录。
            if (step != ResCheckStep.Download)
            {
                _loginPanel.SetTip(LaunchConfig.TipCheckingResources, DownloadStart);

                if (step == ResCheckStep.Initialize)
                {
                    await AddressableHelper.InitializeAsync();
                    token.ThrowIfCancellationRequested();
                    step = ResCheckStep.CheckCatalog;
                }

                // 若已发现更新但尚未更新成功，再次断网时不能放行旧版本。
                bool allowOffline = step == ResCheckStep.CheckCatalog && LaunchConfig.AllowCachedStartup;
                var catalogs = await AddressableHelper.CheckCatalogsAsync(allowOffline);
                token.ThrowIfCancellationRequested();

                // 空列表表示目录已是最新，可正常补下载。null 表示检查失败，只能尝试使用本地缓存。
                cacheOnly = catalogs == null;
                if (catalogs is { Count: > 0 })
                {
                    // 在 await 前设置，确保更新失败时也会从在线检查开始重试。
                    step = ResCheckStep.RequireOnlineCatalog;
                    _loginPanel.SetTip(LaunchConfig.TipUpdatingCatalog, DownloadStart);
                    await AddressableHelper.UpdateCatalogsAsync(catalogs);
                    token.ThrowIfCancellationRequested();
                }
            }

            // 离线缓存不全时保留 CheckCatalog，避免按旧地址补下载。
            if (!cacheOnly)
                step = ResCheckStep.Download;

            _loginPanel.SetTip(
                cacheOnly ? LaunchConfig.TipCheckingCache : LaunchConfig.TipPreparingDownload,
                DownloadStart);

            await AddressableHelper.DownloadAsync(DownloadKeys, OnDownloadProgress, token, cacheOnly);
            token.ThrowIfCancellationRequested();
        }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested && _fsm.CurState == this && _loginPanel)
                HandleFailure(step, error);
            return;
        }
        finally
        {
            _attempt = null;

            // 面板已重新绑定，说明旧任务结束前就再次进入了流程。之前的 StartFrom 被 _attempt 拦截，现在可以重新开始。
            if (token.IsCancellationRequested && _loginPanel)
                StartFrom(ResCheckStep.Initialize);
        }

        if (_fsm.CurState != this || !_loginPanel)
            return;

        _loginPanel.SetTip(LaunchConfig.TipLoadingGame, DownloadEnd);
        ChangeTo<ProcedureLoadDll>();
    }

    private void HandleFailure(ResCheckStep retryFrom, Exception error)
    {
        Log.Warning("启动资源准备失败", retryFrom, error);

        if (retryFrom == ResCheckStep.Initialize)
        {
            // 初始化失败后 Addressables 可能已标记为启动过且没有可用的 Locator。
            _loginPanel.SetTip(LaunchConfig.TipStartupFailed, 0);
            return;
        }

        // 缺少下载入口时，重下同一批资源无法修复目录。
        if (retryFrom == ResCheckStep.Download && error is KeyNotFoundException)
            retryFrom = ResCheckStep.CheckCatalog;

        string message = retryFrom switch
        {
            ResCheckStep.CheckCatalog => LaunchConfig.TipCatalogFailed,
            ResCheckStep.RequireOnlineCatalog => LaunchConfig.TipCatalogUpdateFailed,
            _ => LaunchConfig.TipDownloadFailed
        };

        _retryDialog = LaunchDialog.Show(message, () =>
        {
            _retryDialog = null;
            StartFrom(retryFrom);
        });

        if (!_retryDialog)
            _loginPanel.SetTip(LaunchConfig.TipStartupFailed, 0);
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
        // 起点和终点立即显示，避免重试时残留上次进度，或切换提示时进度条还没走完。
        if (done == 0 || done == total)
            _loginPanel.SetTipImmediate(tip, progress);
        else
            _loginPanel.SetTip(tip, progress);
    }
}
