/*--------------------------------------------------------------
 * File: LaunchPanel.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2025/12/22 11:23:21
 *--------------------------------------------------------------
 */

using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;

public class LaunchPanel : MonoBehaviour, IUpdateable
{
    private const float ProgressPerSecond = 2.5f;

    public TextMeshProUGUI tipText;
    public SlicedFilledImage progressImg;

    private float _targetProgress;

    private void Awake()
    {
        _targetProgress = progressImg.fillAmount;
    }

    private void OnEnable()
    {
        CoreMgr.Update.RegisterUpdate(this, sceneScoped: false);
    }

    private void OnDisable()
    {
        CoreMgr.Update.UnRegisterUpdate(this);
    }

    public void SetTip(string tip, float progress)
    {
        tipText.text = tip;
        _targetProgress = Mathf.Clamp01(progress);
    }

    internal void SetTipImmediate(string tip, float progress)
    {
        SetTip(tip, progress);
        progressImg.fillAmount = _targetProgress;
    }

    public async UniTask FinishAsync()
    {
        SetTip(LaunchConfig.TipLoadComplete, 1f);
        while (this && isActiveAndEnabled && !Mathf.Approximately(progressImg.fillAmount, 1f))
            await UniTask.NextFrame();

        // 留一帧显示满格，再交给大厅流程关闭启动界面。
        if (this && isActiveAndEnabled)
        {
            progressImg.fillAmount = 1f;
            await UniTask.NextFrame();
        }
    }

    void IUpdateable.MyUpdate(float deltaTime, float realDeltaTime)
    {
        float currentProgress = progressImg.fillAmount;
        if (Mathf.Approximately(currentProgress, _targetProgress))
            return;

        progressImg.fillAmount = Mathf.MoveTowards(currentProgress, _targetProgress, ProgressPerSecond * realDeltaTime);
    }
}
