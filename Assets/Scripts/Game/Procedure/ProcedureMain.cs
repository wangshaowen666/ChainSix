/*--------------------------------------------------------------
 * File: ProcedureMain.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/01/06 15:58:20
 *--------------------------------------------------------------
 */

using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using cfg;
using UnityEngine;

public class ProcedureMain : ProcedureBase
{
    public static readonly IReadOnlyList<string> BattleDownloadKeys = Array.AsReadOnly(new[]
    {
        GameConfig.BattleScene, nameof(BattlePanel), SixLineHud.AtlasAddress, DataTableMgr.SixLineLabel
    });

    private CancellationTokenSource _download;
    public override void OnEnter()
    {
        base.OnEnter();

        GameMgr.Event.Register<BattleMode>(GameEvent.ProcedureExitMain, RunProcedure);
        GameMgr.Camera.SetMainCamera(GameConfig.MapCameraName);
        GameMgr.UI.PanelOn(DPnlId.MainPanel);
    }

    public override void OnExit()
    {
        _download?.Cancel();
        _download = null;
        base.OnExit();
        GameMgr.Event.UnRegister<BattleMode>(GameEvent.ProcedureExitMain, RunProcedure);
        GameMgr.UI.PanelOff(DPnlId.MainPanel);
    }

    private void RunProcedure(BattleMode mode)
    {
        if (_download == null)
            EnterBattleAsync(mode).Forget();
    }

    private async UniTask EnterBattleAsync(BattleMode mode)
    {
        var panel = GameMgr.UI.HasPanel(DPnlId.MainPanel) as MainPanel;
        using var download = new CancellationTokenSource();
        _download = download;
        try
        {
            panel?.SetStatus("正在准备战斗...");
            int lastPercent = -1;
            await AddressableHelper.DownloadAsync(BattleDownloadKeys, LaunchConfig.DownloadStallTimeoutSeconds, (done, total) =>
            {
                if (total <= 0) return;
                int percent = (int)(done * 100d / total);
                if (lastPercent == percent) return;
                lastPercent = percent;
                panel?.SetStatus($"下载战斗资源 {percent}%");
            }, download.Token);
            download.Token.ThrowIfCancellationRequested();
            await GameMgr.DataTable.PreloadSixLineAsync();
            download.Token.ThrowIfCancellationRequested();
            _fsm.SetData(ProcedureKey.BattleMode, mode);
            _fsm.SetData(ProcedureKey.SceneName, GameConfig.BattleScene);
            ChangeTo<ProcedureChangeScene>();
        }
        catch (Exception error)
        {
            if (download.IsCancellationRequested || _fsm.CurState != this)
                return;
            panel?.SetStatus("战斗资源加载失败，请再次选择模式重试");
            Log.Warning("战斗资源准备失败", error);
        }
        finally
        {
            if (_download == download)
                _download = null;
        }
    }
}
