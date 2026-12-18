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
    public enum Delivery
    {
        Remote = 2,
        Local = 1
    }

    [Serializable, InlineProperty, HideLabel]
    public class DirRule
    {
        private const string RemotePrefix = "Remote_";
        private const string LocalPrefix = "Local_";

        [LabelText("资源目录")]
        [FolderPath(RequireExistingPath = true)]
        public string dir;
        [HideIf(nameof(subfolderAsGroup))]
        [LabelText("目标组")]
        [Tooltip("填写组名，交付前缀自动生成。")]
        public string group;
        [LabelText("按子目录拆组")] public bool subfolderAsGroup;
        [LabelText("交付位置")] public Delivery delivery = Delivery.Remote;
        [LabelText("每个资源单独打包")] public bool packSeparately;
        [LabelText("标签（逗号分隔）")]
        [Tooltip("命中这条规则的资源都会使用这些 Addressables 标签。")]
        public string labels;

        // 旧配置中的 Auto 序列化为 0，按新的默认值交付。
        public Delivery EffectiveDelivery => delivery == Delivery.Local ? Delivery.Local : Delivery.Remote;
        internal BundledAssetGroupSchema.BundlePackingMode BundleMode => packSeparately
            ? BundledAssetGroupSchema.BundlePackingMode.PackSeparately
            : BundledAssetGroupSchema.BundlePackingMode.PackTogether;

        public string GetGroupName(string child = null)
        {
            string name = (subfolderAsGroup ? child : group)?.Trim() ?? "";
            if (name.StartsWith(RemotePrefix, StringComparison.OrdinalIgnoreCase))
                name = name.Substring(RemotePrefix.Length);
            else if (name.StartsWith(LocalPrefix, StringComparison.OrdinalIgnoreCase))
                name = name.Substring(LocalPrefix.Length);

            if (string.IsNullOrWhiteSpace(name))
                return "";
            string prefix = EffectiveDelivery == Delivery.Local ? LocalPrefix : RemotePrefix;
            return prefix + name;
        }
    }

    [PropertyOrder(-10)]
    [InfoBox("资源地址取文件名，去掉最后一层扩展名。同名资源会在预览时提示。")]
    [LabelText("目录收集（按顺序匹配）")]
    [ListDrawerSettings(DraggableItems = true, ShowItemCount = true, DefaultExpandedState = true,
        NumberOfItemsPerPage = 12)]
    public List<DirRule> dirRules = new List<DirRule>();

    [LabelText("忽略路径")]
    [Tooltip("忽略该路径及其子目录，保留现有条目。")]
    public List<string> ignorePaths = new List<string>();

    public const string AssetPath = "Assets/Res/Config/ResGroupRuleConfig.asset";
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
        config.dirRules.Add(new DirRule { dir = "Assets/Res/Dll", group = "Code_Game", packSeparately = true });
        config.dirRules.Add(new DirRule
        {
            dir = "Assets/Res/LubanData/Bin", group = "DataTable", labels = LaunchConfig.DataTableLabel
        });
        config.dirRules.Add(new DirRule { dir = "Assets/Res/Scenes", group = "Scene" });
        config.dirRules.Add(new DirRule { dir = "Assets/Res/UI", subfolderAsGroup = true });
        config.ignorePaths.Add("Assets/Res/LubanData/Json");
        config.ignorePaths.Add("Assets/Res/Config");
        config.ignorePaths.Add("Assets/Res/Scenes/Launch.scene");
        config.ignorePaths.Add("Assets/Res/UI/BattlePanel/Sprites");
        AssetDatabase.CreateAsset(config, AssetPath);
        AssetDatabase.SaveAssets();
        return config;
    }
}
