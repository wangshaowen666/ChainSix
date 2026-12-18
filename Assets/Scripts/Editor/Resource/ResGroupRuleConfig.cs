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
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

public class ResGroupRuleConfig : ScriptableObject
{
    public enum Delivery
    {
        [LabelText("远程")] Remote = 2,
        [LabelText("本地")] Local = 1
    }

    [Serializable]
    public class DirRule
    {
        private const string RemotePrefix = "Remote_";
        private const string LocalPrefix = "Local_";

        [LabelText("资源目录")]
        [FolderPath(RequireExistingPath = true)]
        public string dir;

        [LabelText("目标组")]
        [Tooltip("填写组名，交付前缀自动生成。")]
        public string group;

        [LabelText("按子目录拆组")] public bool subfolderAsGroup;
        [LabelText("交付位置"), EnumToggleButtons] public Delivery delivery = Delivery.Remote;
        [LabelText("逐个打包")] public bool packSeparately;

        [LabelText("资源标签")]
        [Tooltip("多个标签用逗号分隔，应用于本规则收录的所有资源。")]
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

    [LabelText("资源根目录"), FolderPath(RequireExistingPath = true)]
    [Tooltip("只管理该目录下的资源。更换根目录后，原目录中未迁移的条目会保留。")]
    public string resourceRoot = "Assets/Res";

    [Title("网络请求配置"), LabelText("Catalog 请求超时（秒）"), MinValue(0)]
    [Tooltip("0 表示不超时。写入随主包发布的 Addressables 初始化设置。")]
    public int catalogRequestTimeoutSeconds = 5;

    [LabelText("Bundle 请求超时（秒）"), MinValue(0), MaxValue(short.MaxValue)]
    [Tooltip("单个远端 Bundle 连续未收到数据的超时时间，0 表示不超时。")]
    public int bundleRequestTimeoutSeconds = 10;

    [LabelText("Bundle 失败重试次数"), MinValue(0), MaxValue(128)]
    public int bundleRetryCount = 1;

    [Title("资源收集")]
    [LabelText("目录收集（按顺序匹配）")]
    [Tooltip("拖动调整优先级，先匹配的规则生效。资源地址取文件名并去掉最后一层扩展名，同名资源会在预览时提示。")]
    [ListDrawerSettings(DraggableItems = true, ShowItemCount = true, DefaultExpandedState = true,
        NumberOfItemsPerPage = 12)]
    public List<DirRule> dirRules = new List<DirRule>();

    [LabelText("忽略路径")]
    [Tooltip("忽略该路径及其子目录，保留现有条目。")]
    public List<string> ignorePaths = new List<string>();

    public const string AssetPath = EditorConfigAsset.Folder + "/" + nameof(ResGroupRuleConfig) + ".asset";
    public const string ContentUpdateGroupPrefix = "Remote_ContentUpdate";

    internal bool BundleRequestsChanged(BundledAssetGroupSchema schema)
    {
        return schema.Timeout != bundleRequestTimeoutSeconds || schema.RetryCount != bundleRetryCount;
    }

    internal void ApplyBundleRequests(BundledAssetGroupSchema schema)
    {
        schema.Timeout = bundleRequestTimeoutSeconds;
        schema.RetryCount = bundleRetryCount;
    }

    public static ResGroupRuleConfig Load() => EditorConfigAsset.Load<ResGroupRuleConfig>();

    public static ResGroupRuleConfig LoadOrCreate() => EditorConfigAsset.Load<ResGroupRuleConfig>(createIfMissing: true);
}
