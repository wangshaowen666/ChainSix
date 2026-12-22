/*--------------------------------------------------------------
 * File: ProcedurePreload.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2025/11/13 13:36:48
 *--------------------------------------------------------------
 */

using Cysharp.Threading.Tasks;
using UnityEngine;

public static class ProcedureKey
{
    public const string SceneName = "sceneNm";
    public const string BattleMode = "battleMode";
}

public class ProcedurePreload : ProcedureBase
{
    private LaunchPanel _loginPanel;

    public override void OnEnter()
    {
        base.OnEnter();
        GameMgr.Camera.BindUICamera(_fsm.GetData<Camera>(LaunchConfig.UICameraKey));
        AsyncRun().Forget();
    }

    private async UniTaskVoid AsyncRun()
    {
        _loginPanel = _fsm.GetData<LaunchPanel>(LaunchConfig.LaunchPanelKey);
        _loginPanel.SetTip(GameConfig.TipLoadingDataTables, .9f);
        try
        {
            await GameMgr.DataTable.PreloadTableBytesAsync();
            _ = GameMgr.DataTable.TbUIPanel;
            _fsm.SetData(ProcedureKey.BattleMode, BattleMode.SixLineEndless);
            _fsm.SetData(ProcedureKey.SceneName, GameConfig.MainScene);
            ChangeTo<ProcedureChangeScene>();
        }
        catch (System.Exception error)
        {
            Log.Warning("配置表加载失败", error);
            LaunchDialog.Show(GameConfig.TipDataTableLoadFailed, () => AsyncRun().Forget());
        }
    }
}
