/*--------------------------------------------------------------
 * File: ProcedureChangeScene.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2025/12/22 18:26:05
 *--------------------------------------------------------------
 */

using cfg;
using Cysharp.Threading.Tasks;
using UnityEngine;

public class ProcedureChangeScene : ProcedureBase
{
    private string _curScene;
    public override void OnEnter()
    {
        base.OnEnter();

        var nm = _fsm.GetData<string>(ProcedureKey.SceneName);
        if (string.IsNullOrEmpty(nm))
        {
            Log.Error("不存在的场景：", nm);
            return;
        }

        // _curScene为空意味着首次从登陆进入主界面
        if (!string.IsNullOrEmpty(_curScene))
        {
            GameMgr.OnSceneExit(_curScene);
            CoreMgr.OnSceneExit(_curScene);
        }

        LoadSceneAsync(nm).Forget();
    }

    private async UniTaskVoid LoadSceneAsync(string nm)
    {
        var firstLoad = string.IsNullOrEmpty(_curScene);
        var launchPanel = firstLoad ? _fsm.GetData<LaunchPanel>(LaunchConfig.LaunchPanelKey) : null;
        if (launchPanel)
            launchPanel.SetTip(GameConfig.TipLoadingScene, .9f);
        if (!firstLoad)
            GameMgr.UI.PanelOn(DPnlId.LoadingPanel);

        var loaded = await CoreMgr.Res.LoadSceneAsync(nm, launchPanel ? progress =>
            launchPanel.SetTip(GameConfig.TipLoadingScene, .9f + .09f * progress) : null);
        if (!firstLoad)
            GameMgr.UI.PanelOff(DPnlId.LoadingPanel);

        if (!loaded)
        {
            LaunchDialog.Show("场景加载失败，请重试。", () => LoadSceneAsync(nm).Forget());
            return;
        }

        if (launchPanel)
            await launchPanel.FinishAsync();

        switch (nm)
        {
            case GameConfig.MainScene:
                ChangeTo<ProcedureMain>();
                break;

            case GameConfig.BattleScene:
            case GameConfig.NetworkScene:
                ChangeTo<ProcedureBattle>();
                break;
            
            case GameConfig.TestScene:
                ChangeTo<ProcedureTest>();
                break;
        }

        if (firstLoad)
        {
            _fsm.RemoveData(LaunchConfig.LaunchPanelKey);
            if (launchPanel)
                Object.Destroy(launchPanel.gameObject);
        }

        _curScene = nm;
    }
}
