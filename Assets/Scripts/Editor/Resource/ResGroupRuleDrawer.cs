using Sirenix.OdinInspector.Editor;
using Sirenix.Utilities.Editor;
using UnityEditor;
using UnityEngine;
using DirRule = ResGroupRuleConfig.DirRule;

// 只接管单条规则的布局，排序、增删和撤销仍交给 Odin。
internal sealed class ResGroupRuleDrawer : OdinValueDrawer<DirRule>
{
    private static readonly string[] GroupModes = { "指定分组", "按子目录" };
    private static readonly string[] PackModes = { "合并打包", "逐个打包" };

    private static GUIStyle _badgeStyle;

    protected override void DrawPropertyLayout(GUIContent label)
    {
        var rule = ValueEntry.SmartValue;
        if (rule == null)
        {
            CallNextDrawer(label);
            return;
        }

        DrawHeader(rule);
        if (!Property.State.Expanded)
            return;

        GUIHelper.PushLabelWidth(70);
        try
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUILayout.Space(3);
                Property.Children[nameof(rule.dir)].Draw();
                GUILayout.Space(2);
                DrawMode(nameof(rule.subfolderAsGroup), "分组方式", GroupModes);
                if (!rule.subfolderAsGroup)
                    Property.Children[nameof(rule.group)].Draw();
                GUILayout.Space(3);
                Property.Children[nameof(rule.delivery)].Draw();
                DrawMode(nameof(rule.packSeparately), "打包方式", PackModes);
                GUILayout.Space(3);
                Property.Children[nameof(rule.labels)].Draw();
                GUILayout.Space(3);
            }
        }
        finally
        {
            GUIHelper.PopLabelWidth();
        }
    }

    private void DrawHeader(DirRule rule)
    {
        var rect = EditorGUILayout.GetControlRect(false, 42);
        bool expanded = Property.State.Expanded;
        if (GUI.Button(rect, GUIContent.none, GUIStyle.none))
        {
            Property.State.Expanded = !expanded;
            GUIHelper.RequestRepaint();
        }
        EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
        if (Event.current.type != EventType.Repaint)
            return;

        if (expanded || rect.Contains(Event.current.mousePosition))
            EditorGUI.DrawRect(rect, new Color(.3f, .6f, 1f, expanded ? .12f : .06f));
        EditorStyles.foldout.Draw(new Rect(rect.x + 4, rect.center.y - 8, 16, 16), false, false, expanded, false);

        string name = rule.GetGroupName("{子目录}");
        string path = string.IsNullOrWhiteSpace(rule.dir) ? "请选择资源目录" : rule.dir;
        var title = new Rect(rect.x + 20, rect.y + 3, rect.width - 26, 18);
        var subtitle = new Rect(title.x, rect.y + 21, title.width, 17);
        if (rect.width >= 180)
        {
            var badge = new Rect(rect.xMax - 71, rect.center.y - 10, 66, 20);
            title.xMax = subtitle.xMax = badge.x - 6;
            EditorGUI.DrawRect(badge, rule.packSeparately ? new Color(.2f, .7f, .54f, .23f) : new Color(.45f, .6f, .8f, .16f));
            _badgeStyle ??= new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, fontSize = 11 };
            GUI.Label(badge, rule.packSeparately ? PackModes[1] : PackModes[0], _badgeStyle);
        }
        GUI.Label(title, new GUIContent(string.IsNullOrEmpty(name) ? "未设置目标组" : name, name), EditorStyles.boldLabel);
        GUI.Label(subtitle, new GUIContent(path, path), EditorStyles.miniLabel);
    }

    private void DrawMode(string field, string label, string[] choices)
    {
        var entry = Property.Children[field].ValueEntry;
        var rect = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), new GUIContent(label));
        int selected = entry.ValueState == PropertyValueState.PrimitiveValueConflict ? -1 : (bool)entry.WeakSmartValue ? 1 : 0;
        int next = GUI.Toolbar(rect, selected, choices, EditorStyles.miniButton);
        if (next >= 0 && next != selected)
            entry.WeakSmartValue = next == 1;
    }
}
