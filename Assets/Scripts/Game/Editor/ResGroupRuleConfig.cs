/*--------------------------------------------------------------
 * File: ResGroupRuleConfig.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/09/20
 *--------------------------------------------------------------
 */

using System;
using System.Collections.Generic;
using Sirenix.OdinInspector;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

public class ResGroupRuleConfig : ScriptableObject
{
    public enum AddressMode
    {
        FileName,
        RelativeToResRoot
    }

    [Serializable]
    public class DirRule
    {
        [LabelText("资源目录")]
        [FolderPath(RequireExistingPath = true)]
        public string dir;
        [LabelText("子文件夹即组名")] public bool subfolderAsGroup;
        [HideIf("subfolderAsGroup")]
        [LabelText("默认入组")] public string group;
        [ShowIf("subfolderAsGroup")]
        [LabelText("组名前缀")] public string groupNamePrefix;
        [LabelText("仅限扩展名(空=全部)")] public string extensions;
        [LabelText("地址规则")] public AddressMode addressMode;
        [LabelText("Label(逗号分隔)")] public string labels;
    }

    [Serializable]
    public class ExceptionRule
    {
        [LabelText("资源")] public UnityEngine.Object asset;
        [LabelText("撤销可寻址条目")] public bool unmanage;
        [LabelText("覆盖组(空=按目录规则)")] public string groupOverride;
        [LabelText("覆盖地址(空=按目录规则)")] public string addressOverride;
        [LabelText("覆盖Label(空=按目录规则)")] public string labelsOverride;
    }

    [Serializable]
    public class GroupRule
    {
        [LabelText("组名或前缀")] public string name;
        [LabelText("前缀匹配")] public bool matchPrefix;
        [LabelText("Bundle 分包模式")] public BundledAssetGroupSchema.BundlePackingMode bundleMode;
        [LabelText("Prevent Updates")] public bool preventUpdates;
    }

    [LabelText("资源收集规则(按列表顺序匹配)")]
    [ListDrawerSettings(DraggableItems = true, ShowItemCount = true)]
    public List<DirRule> dirRules = new List<DirRule>();

    [LabelText("单资源例外")]
    [TableList(AlwaysExpanded = true)]
    public List<ExceptionRule> exceptions = new List<ExceptionRule>();

    [LabelText("组策略(精确名优先，其次取最长前缀)")]
    public List<GroupRule> groupRules = new List<GroupRule>();

    [LabelText("忽略路径前缀(保留现有条目)")]
    public List<string> ignorePaths = new List<string>();

    [LabelText("受保护的手工组(精确组名)")]
    public List<string> unmanagedGroups = new List<string> { BuiltInGroupName };

    public const string AssetPath = "Assets/Res/Config/ResGroupRuleConfig.asset";
    public const string BuiltInGroupName = "Built In Data";
    public const string ContentUpdateGroupPrefix = "Remote_ContentUpdate";

    public static ResGroupRuleConfig Load()
    {
        var config = AssetDatabase.LoadAssetAtPath<ResGroupRuleConfig>(AssetPath);
        if (config != null)
            return config;

        string[] guids = AssetDatabase.FindAssets("t:ResGroupRuleConfig");
        return guids.Length == 1
            ? AssetDatabase.LoadAssetAtPath<ResGroupRuleConfig>(AssetDatabase.GUIDToAssetPath(guids[0]))
            : null;
    }

    public static ResGroupRuleConfig LoadOrCreate()
    {
        var config = Load();
        if (config != null || AssetDatabase.FindAssets("t:ResGroupRuleConfig").Length > 0)
            return config;

        config = CreateInstance<ResGroupRuleConfig>();
        config.dirRules.Add(new DirRule { dir = "Assets/Res/Dll", group = "Remote_GameDll", extensions = ".bytes" });
        config.dirRules.Add(new DirRule { dir = "Assets/Res/LubanData/Bin", group = "Remote_DataTable", extensions = ".bytes", labels = "datatable" });
        config.dirRules.Add(new DirRule { dir = "Assets/Res/UI", subfolderAsGroup = true, groupNamePrefix = "Remote_", extensions = ".prefab" });
        config.dirRules.Add(new DirRule { dir = "Assets/Res/Scenes", group = "Remote_Scene", extensions = ".scene" });
        config.groupRules.Add(new GroupRule { name = "Remote_Scene", bundleMode = BundledAssetGroupSchema.BundlePackingMode.PackSeparately });
        config.ignorePaths.Add("Assets/Res/LubanData/Json");
        config.ignorePaths.Add("Assets/Res/Config");
        config.ignorePaths.Add("Assets/Res/Scenes/Launch.scene");
        AssetDatabase.CreateAsset(config, AssetPath);
        AssetDatabase.SaveAssets();
        return config;
    }
}
