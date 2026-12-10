/*--------------------------------------------------------------
 * File: ManagerBase.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/05/20 10:43:14 
 *--------------------------------------------------------------
 */

using System;
using UnityEngine;

public abstract class ManagerBase 
{
    /// <summary>
    /// 初始化
    /// </summary>
    public virtual void OnInit()
    {

    }

    /// <summary>场景退出时清理相关状态。</summary>
    /// <param name="sceneNm">正在离开的场景名。</param>
    public virtual void OnSceneExit(string sceneNm)
    {
    }
}