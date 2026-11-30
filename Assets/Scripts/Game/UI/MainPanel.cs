/*--------------------------------------------------------------
 * File: MainPanel.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2025/12/31 18:43:16
 *--------------------------------------------------------------
 */

using cfg;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>六连珠模式入口，场景切换交给 ProcedureMain。</summary>
public class MainPanel : UIPanelBase
{
    private TMP_Text _status;

    public void SetStatus(string text) => _status.text = text;

    public override void OnInit(DUIPanel cfg)
    {
        base.OnInit(cfg);
        var safeArea = CreateRect(transform, "ModeSafeArea", Vector2.zero, Vector2.one);
        safeArea.gameObject.AddComponent<SafeArea>();
        var content = CreateRect(safeArea, "ModeSelection", Vector2.zero, Vector2.one);
        var fit = content.gameObject.AddComponent<AspectRatioFitter>();
        fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        fit.aspectRatio = 9f / 16f;

        _status = CreateText(content, "LoadStatus", "", 55, new Vector2(.1f, .21f), new Vector2(.9f, .29f));
        CreateText(content, "Title", "六连珠", 180, new Vector2(.10f, .67f), new Vector2(.90f, .82f));
        CreateMode(content, "Endless", "无尽模式", "单人挑战", .47f, new Color(.16f, .36f, .46f),
            BattleMode.SixLineEndless);
        CreateMode(content, "Versus", "双人对战", "布局预览", .31f, new Color(.22f, .27f, .38f),
            BattleMode.SixLine);
    }

    private static void CreateMode(Transform parent, string name, string title, string detail, float bottom,
        Color color, BattleMode mode)
    {
        var rt = CreateRect(parent, name, new Vector2(.10f, bottom), new Vector2(.90f, bottom + .125f));
        rt.gameObject.AddComponent<Image>().color = color;
        CreateText(rt, "Title", title, 110, new Vector2(.03f, .39f), new Vector2(.97f, .94f));
        CreateText(rt, "Detail", detail, 62, new Vector2(.03f, .08f), new Vector2(.97f, .43f)).color =
            new Color(.78f, .84f, .91f);
        rt.gameObject.AddComponent<Button>().onClick.AddListener(() => GameMgr.Event.Send(GameEvent.ProcedureExitMain, mode));
    }

    private static TMP_Text CreateText(Transform parent, string name, string content, float maxSize, Vector2 min,
        Vector2 max)
    {
        var rt = CreateRect(parent, name, min, max);
        var text = rt.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = TMP_Settings.defaultFontAsset;
        text.text = content;
        text.enableAutoSizing = true;
        text.fontSizeMin = 12f;
        text.fontSizeMax = maxSize;
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }

    private static RectTransform CreateRect(Transform parent, string name, Vector2 min, Vector2 max)
    {
        var go = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = min;
        rt.anchorMax = max;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        return rt;
    }
}
