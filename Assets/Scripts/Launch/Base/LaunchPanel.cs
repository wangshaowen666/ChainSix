/*--------------------------------------------------------------
 * File: LoginPanel.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2025/12/22 11:23:21
 *--------------------------------------------------------------
 */

using System;
using UnityEngine;
using TMPro;
using UnityEngine.UI;

public class LaunchPanel : MonoBehaviour
{
    public TextMeshProUGUI tipText;
    public SlicedFilledImage progressImg;
    private Button _retry;

    public void SetTip(string tip, float progress)
    {
        if (_retry != null)
        {
            _retry.interactable = false;
            _retry.onClick.RemoveAllListeners();
            tipText.raycastTarget = false;
        }
        tipText.text = tip;
        progressImg.fillAmount = progress;
    }
    public void ShowRetry(string tip, Action retry)
    {
        SetTip(tip, 0);
        if (_retry == null)
            _retry = tipText.gameObject.AddComponent<Button>();
        _retry.interactable = true;
        tipText.raycastTarget = true;
        _retry.onClick.AddListener(() => retry());
    }
}
