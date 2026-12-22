using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using PlannedEntry = ResGroupSyncer.PlannedEntry;
using SyncReport = ResGroupSyncer.SyncReport;

// 项目入口由运行时清单定义。编辑器加载时注册，让命令行校验也能在未打开 ToolBox 时执行。
[InitializeOnLoad]
public static class ResGroupValidator
{
    private static readonly Dictionary<string, (IReadOnlyList<string> Required, IReadOnlyList<string> Optional)> Batches = new();

    static ResGroupValidator()
    {
        ResGroupSyncer.ValidateEntries += Validate;
    }

    public static void RegisterBatch(string name, IReadOnlyList<string> requiredKeys, IReadOnlyList<string> optionalKeys = null)
    {
        Batches.Add(name, (requiredKeys, optionalKeys ?? System.Array.Empty<string>()));
    }

    private static void Validate(IReadOnlyCollection<PlannedEntry> entries, SyncReport report)
    {
        var addresses = entries.ToDictionary(entry => entry.address);
        var labels = new HashSet<string>(entries.SelectMany(entry => entry.labels));
        var homeKeys = new HashSet<string>(LaunchConfig.GetDownloadKeys(includeDlls: true));
        foreach (string key in homeKeys)
        {
            // DLL 按地址逐个加载，配置表按标签批量加载，二者不能用同名的另一种入口替代。
            if (LaunchConfig.HotDlls.Contains(key) || LaunchConfig.AotDlls.Contains(key))
            {
                if (!addresses.TryGetValue(key, out var dll) || !IsTextAsset(dll))
                    report.errors.Add($"缺少程序集地址或资源不是 TextAsset: {key}");
            }
            else if (key == LaunchConfig.DataTableLabel)
            {
                if (!entries.Any(entry => entry.labels.Contains(key) && IsTextAsset(entry)))
                    report.errors.Add($"配置表标签 {key} 下没有可加载的 TextAsset，请检查目录规则。");
            }
            else if (!addresses.ContainsKey(key) && !labels.Contains(key))
                report.errors.Add($"下载批次缺少资源入口: {key}。请检查资源文件是否存在并被收录。");
        }

        foreach (var batch in Batches)
        {
            foreach (string key in batch.Value.Required)
                if (!addresses.ContainsKey(key) && !labels.Contains(key))
                    report.errors.Add($"{batch.Key}批次缺少资源入口: {key}");
        }

        if (report.success && Batches.Count > 0)
            CheckBatchDependencies(entries, homeKeys, report);
    }

    private static bool IsTextAsset(PlannedEntry entry) => AssetDatabase.GetMainAssetTypeAtPath(entry.path) == typeof(TextAsset);

    private static void CheckBatchDependencies(IReadOnlyCollection<PlannedEntry> entries, HashSet<string> homeKeys, SyncReport report)
    {
        var homeEntries = entries.Where(entry => homeKeys.Contains(entry.address) || entry.labels.Any(homeKeys.Contains)).ToArray();
        var homePaths = homeEntries.Select(entry => entry.path)
            .Concat(EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path))
            .Distinct().ToArray();
        var dependencies = new HashSet<string>(AssetDatabase.GetDependencies(homePaths, true));

        // 只提示启动资源意外引用的独立包，显式共用的 Bundle 已计入启动批次。
        var homeBundles = homeEntries.Select(entry => entry.bundleKey).ToHashSet();
        foreach (var batch in Batches)
        {
            var keys = new HashSet<string>(batch.Value.Required);
            keys.UnionWith(batch.Value.Optional);
            var bundles = entries.Where(entry => keys.Contains(entry.address) || entry.labels.Any(keys.Contains))
                .Select(entry => entry.bundleKey).ToHashSet();
            bundles.ExceptWith(homeBundles);
            foreach (var entry in entries)
            {
                if (dependencies.Contains(entry.path) && bundles.Contains(entry.bundleKey))
                    report.warnings.Add($"启动时会提前下载{batch.Key}批次的 Bundle: {entry.path} ({entry.group})");
            }
        }
    }
}
