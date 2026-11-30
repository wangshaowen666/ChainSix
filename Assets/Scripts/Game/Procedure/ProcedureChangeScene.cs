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
    private LaunchPanel _retryPanel;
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
            GameMgr.UI.PanelOn(DPnlId.LoadingPanel);
            GameMgr.OnSceneExit(_curScene);
            CoreMgr.OnSceneExit();
        }

        LoadSceneAsync(nm).Forget();
    }

    private async UniTaskVoid LoadSceneAsync(string nm)
    {
        _retryPanel?.SetTip("正在加载场景...", 0);
        if (!await CoreMgr.Res.LoadSceneAsync(nm))
        {
            GameMgr.UI.PanelOff(DPnlId.LoadingPanel);
            ShowRetry(nm);
            return;
        }

        if (_retryPanel != null && !string.IsNullOrEmpty(_curScene))
            Object.Destroy(_retryPanel.gameObject);
        _retryPanel = null;
        
        GameMgr.UI.PanelOff(DPnlId.LoadingPanel);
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

        if (string.IsNullOrEmpty(_curScene))
        {
            var loadingPanel = _fsm.GetData<LaunchPanel>(LaunchConfig.LaunchPanel);
            _fsm.RemoveData(LaunchConfig.LaunchPanel);
            UnityEngine.Object.Destroy(loadingPanel.gameObject);
        }
        
        _curScene = nm;
    }

    private void ShowRetry(string address)
    {
        if (_retryPanel == null)
        {
            if (string.IsNullOrEmpty(_curScene))
                _retryPanel = _fsm.GetData<LaunchPanel>(LaunchConfig.LaunchPanel);
            else
            {
                var prefab = Resources.Load<GameObject>(LaunchConfig.LaunchPath);
                var uiRoot = GameObject.Find(LaunchConfig.UIRoot);
                _retryPanel = Object.Instantiate(prefab, uiRoot.transform).GetComponent<LaunchPanel>();
                _retryPanel.transform.SetAsLastSibling();
            }
        }
        _retryPanel.ShowRetry("场景加载失败，点击重试", () => LoadSceneAsync(address).Forget());
    }
}
