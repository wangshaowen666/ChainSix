/*--------------------------------------------------------------
 * File: AssetBundleTool.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2025/12/26 10:51:41 
 *--------------------------------------------------------------
 */
using Sirenix.OdinInspector;
using Sirenix.OdinInspector.Editor;
using Sirenix.Utilities;
using Sirenix.Utilities.Editor;
using UnityEditor;
using UnityEngine;

public partial class ToolBox : OdinEditorWindow
{
    [Title("日志信息")]
    [HideLabel]
    [CustomValueDrawer("DrawLogFieldWithButtons")]
    public string logInfoTextField = "";
    
    [System.NonSerialized]
    private GUIStyle _logTextAreaStyle;
    private Vector2 _logScrollPosition;

    private string DrawLogFieldWithButtons(string value, GUIContent label)
    {
        const float buttonWidth = 80f;
        const float buttonHeight = 25f;
        const float gap = 4f;
        var row = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight * 6f,
            GUILayout.MinWidth(buttonWidth + gap + 1f), GUILayout.ExpandWidth(true));
        var clearRect = new Rect(row.xMax - buttonWidth, row.y, buttonWidth, buttonHeight);
        var testRect = new Rect(clearRect.x, clearRect.yMax + gap, buttonWidth, buttonHeight);
        var logRect = new Rect(row.x, row.y, Mathf.Max(1f, clearRect.x - gap - row.x), row.height);

        if (_logTextAreaStyle == null)
        {
            var textColor = EditorGUIUtility.isProSkin ? new Color(0.83f, 0.83f, 0.83f) : new Color(0.13f, 0.13f, 0.13f);
            _logTextAreaStyle = new GUIStyle
            {
                wordWrap = true,
                padding = new RectOffset(4, 4, 3, 3),
                normal = { textColor = textColor },
                hover = { textColor = textColor },
                active = { textColor = textColor },
                focused = { textColor = textColor },
            };
        }

        // 输入框的边框固定在视口上，避免跟着日志内容滚动。
        GUI.Box(logRect, GUIContent.none, EditorStyles.textField);
        var viewport = new Rect(logRect.x + 1f, logRect.y + 1f,
            Mathf.Max(1f, logRect.width - 2f), logRect.height - 2f);
        var content = new GUIContent(value);
        float textWidth = viewport.width;
        float textHeight = _logTextAreaStyle.CalcHeight(content, textWidth);
        if (textHeight > viewport.height)
        {
            var scrollBar = GUI.skin.verticalScrollbar;
            textWidth = Mathf.Max(1f, textWidth - scrollBar.fixedWidth - scrollBar.margin.left);
            textHeight = _logTextAreaStyle.CalcHeight(content, textWidth);
        }

        var textRect = new Rect(0f, 0f, textWidth, Mathf.Max(viewport.height, textHeight));
        _logScrollPosition = GUI.BeginScrollView(viewport, _logScrollPosition, textRect);
        EditorGUI.SelectableLabel(textRect, value, _logTextAreaStyle);
        GUI.EndScrollView();

        var previousColor = GUI.color;
        GUI.color = Color.green;
        bool clear = GUI.Button(clearRect, "清除");
        GUI.color = previousColor;
        if (clear)
        {
            value = "";
            _logScrollPosition = Vector2.zero;
        }

        if (GUI.Button(testRect, "测试"))
        {
            value = Test();
            _logScrollPosition = Vector2.zero;
        }

        return value;
    }

    [InlineEditor]
    [Title("路径配置")]
    [HideLabel]
    public EditorPathConfig editorPathConfig;

    [InlineEditor]
    [Title("资源分组")]
    [HideLabel]
    public ResGroupRuleConfig resGroupRuleConfig;
    
    [MenuItem("Tools/Game/工具箱", false, 10)]
    private static void OpenWindow()
    {
        var window = GetWindow<ToolBox>();
        window.position = GUIHelper.GetEditorWindowRect().AlignCenter(700, 700);
    }
    protected override void OnEnable()
    {
        if (editorPathConfig ==null)
        {
            string[] guids = AssetDatabase.FindAssets("t:EditorPathConfig");
            if (guids.Length > 0)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[0]);
                editorPathConfig = AssetDatabase.LoadAssetAtPath<EditorPathConfig>(path);
            }
            else
            {
                // 创建默认配置文件
                editorPathConfig = CreateInstance<EditorPathConfig>();
                AssetDatabase.CreateAsset(editorPathConfig, "Assets/Res/Config/EditorPathConfig.asset");
                AssetDatabase.SaveAssets();
            }
        }

        if (resGroupRuleConfig == null)
            resGroupRuleConfig = ResGroupRuleConfig.LoadOrCreate();
    }
    
    //[OnInspectorGUI] private void Space1() { GUILayout.Space(20); }
    
    private string Test()
    {
        return "a.ToString();";
    }

    private void AddLogInfo(string str)
    {
        logInfoTextField = (str + "\n") + logInfoTextField;
    }
}