/*--------------------------------------------------------------
 * File: ProcedureMain.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/01/06 15:58:20 
 *--------------------------------------------------------------
 */

using System;
using cfg;
using UnityEngine;

public class ProcedureMain : ProcedureBase
{
    public override void OnEnter()
    {
        base.OnEnter();
        
        GameMgr.Event.Register<BattleMode>(GameEvent.ProcedureExitMain, RunProcedure);
        GameCamera.SetMainCamera(GameCamera.MapCameraName);
        GameMgr.UI.PanelOn(DPnlId.MainPanel);
    }

    public override void OnExit()
    {
        base.OnExit();
        GameMgr.Event.UnRegister<BattleMode>(GameEvent.ProcedureExitMain, RunProcedure);
        GameMgr.UI.PanelOff(DPnlId.MainPanel);
    }

    private void RunProcedure(BattleMode mode)
    {
        _fsm.SetData(ProcedureKey.BattleMode, mode);
        _fsm.SetData(ProcedureKey.SceneName, GameConfig.BattleScene);
        ChangeTo<ProcedureChangeScene>();
    }
}