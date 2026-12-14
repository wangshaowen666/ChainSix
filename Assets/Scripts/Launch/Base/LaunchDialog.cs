using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

[RequireComponent(typeof(Canvas))]
public sealed class LaunchDialog : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI messageText;
    [SerializeField] private Button retryButton;

    private Action _retry;

    public static LaunchDialog Show(string message, Action retry)
    {
        var uiRoot = GameObject.Find(LaunchConfig.UIRoot);
        var prefab = Resources.Load<GameObject>(LaunchConfig.DialogPath);
        if (!uiRoot || !prefab || !prefab.TryGetComponent<LaunchDialog>(out var template))
        {
            Log.Error("加载启动提示弹窗失败：", message);
            return null;
        }

        var dialog = Object.Instantiate(template, uiRoot.transform);
        var canvas = dialog.GetComponent<Canvas>();
        canvas.worldCamera = canvas.rootCanvas.worldCamera;
        dialog.messageText.text = message;
        dialog._retry = retry;
        return dialog;
    }

    private void Awake()
    {
        retryButton.onClick.AddListener(Retry);
    }

    private void Retry()
    {
        var retry = _retry;
        Close();
        retry?.Invoke();
    }

    internal void Close()
    {
        _retry = null;
        gameObject.SetActive(false);
        Destroy(gameObject);
    }
}
