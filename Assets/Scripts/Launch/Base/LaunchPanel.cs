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
    private bool _animating;

    private void Awake()
    {
        _targetProgress = progressImg.fillAmount;
    }

    private void OnEnable()
    {
        StartProgress();
    }

    private void OnDisable()
    {
        StopProgress();
    }

    public void SetTip(string tip, float progress)
    {
        tipText.text = tip;
        _targetProgress = Mathf.Clamp01(progress);
        StartProgress();
    }

    public async UniTask FinishAsync()
    {
        SetTip("加载完成", 1f);
        while (_animating)
            await UniTask.NextFrame();

        // 留一帧显示满格，再交给大厅流程关闭启动界面。
        if (this && isActiveAndEnabled)
            await UniTask.NextFrame();
    }

    void IUpdateable.MyUpdate(float deltaTime, float realDeltaTime)
    {
        progressImg.fillAmount = Mathf.MoveTowards(progressImg.fillAmount, _targetProgress, ProgressPerSecond * realDeltaTime);
        if (progressImg.fillAmount == _targetProgress)
            StopProgress();
    }

    private void StartProgress()
    {
        if (_animating || !isActiveAndEnabled || progressImg.fillAmount == _targetProgress)
            return;

        CoreMgr.Update.RegisterUpdate(this, sceneScoped: false);
        _animating = true;
    }

    private void StopProgress()
    {
        if (!_animating)
            return;

        _animating = false;
        CoreMgr.Update.UnRegisterUpdate(this);
    }
}
