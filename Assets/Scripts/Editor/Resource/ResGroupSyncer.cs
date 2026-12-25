/*--------------------------------------------------------------
 * File: ResGroupSyncer.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/09/20
 *--------------------------------------------------------------
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build.AnalyzeRules;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;

public static class ResGroupSyncer
{
    private const string BuiltInGroupName = "Built In Data";
    private const int MaxReportLines = 40;

    public class SyncReport
    {
        public readonly List<string> infos = new List<string>();
        public readonly List<string> warnings = new List<string>();
        public readonly List<string> errors = new List<string>();
        public string summary = "";
        public bool hasChanges;
        public bool success => errors.Count == 0;
    }

    // 项目校验只读取本次计划，预览、同步、构建和 CI 共用同一入口。
    public static event Action<IReadOnlyCollection<PlannedEntry>, SyncReport> ValidateEntries;

    public sealed class PlannedEntry
    {
        public readonly string guid;
        public readonly string path;
        public readonly string group;
        public readonly string address;
        public readonly IReadOnlyList<string> labels;
        public readonly (string group, bool scene, string guid) bundleKey;

        internal PlannedEntry(string guid, string path, string group, string address, IReadOnlyList<string> labels, bool packSeparately)
        {
            this.guid = guid;
            this.path = path;
            this.group = group;
            this.address = address;
            this.labels = labels;

            // PackTogether 仍会把场景和普通资源打进不同 Bundle。
            string extension = Path.GetExtension(path);
            bool scene = extension.Equals(".unity", StringComparison.OrdinalIgnoreCase) ||
                         extension.Equals(".scene", StringComparison.OrdinalIgnoreCase);
            bundleKey = (group, scene, packSeparately ? guid : null);
        }
    }

    private class DirectoryRule
    {
        public int index;
        public string path;
        public ResGroupRuleConfig.DirRule source;
        public IReadOnlyList<string> labels;
    }

    private class SyncPlan
    {
        public readonly Dictionary<string, PlannedEntry> entries = new Dictionary<string, PlannedEntry>();
        public readonly Dictionary<string, ResGroupRuleConfig.DirRule> groups = new Dictionary<string, ResGroupRuleConfig.DirRule>();
        public readonly Dictionary<string, AddressableAssetGroup> existingGroups = new Dictionary<string, AddressableAssetGroup>();
        public readonly Dictionary<string, AddressableAssetEntry> existingEntries = new Dictionary<string, AddressableAssetEntry>();
        public readonly HashSet<string> removals = new HashSet<string>();
        public readonly Dictionary<string, string> packedSpriteAtlases = new Dictionary<string, string>();
        public readonly SortedSet<string> groupRemovals = new SortedSet<string>(StringComparer.Ordinal);
    }

    public static bool SyncAndReport(Action<string> log, bool apply = true, bool contentUpdate = false)
    {
        return WriteReport(Sync(apply, contentUpdate), log);
    }

    public static void ValidateBatch()
    {
        var report = Sync(false);
        if (!WriteReport(report, message => Log.Info(message)))
            throw new UnityEditor.Build.BuildFailedException("资源分组校验失败");
        if (report.hasChanges)
            throw new UnityEditor.Build.BuildFailedException("有待同步的资源分组差异");
    }

    public static bool AnalyzeAndReport(Action<string> log)
    {
        var report = Sync(false);
        if (!report.success)
            return WriteReport(report, log);

        var settings = AddressableAssetSettingsDefaultObject.Settings;
        ResGroupAtlasCheck.Analyze(settings, report.warnings, report.infos);
        if (report.hasChanges)
        {
            report.summary = "请同步分组差异后运行跨 Bundle 重复依赖分析";
        }
        else
        {
            var rule = new CheckBundleDupeDependencies();
            report.warnings.AddRange(rule.RefreshAnalysis(settings)
                .Where(result => !result.resultName.Contains("No issues found"))
                .Select(result => result.resultName));
            report.summary = report.warnings.Count == 0 ? "重复依赖分析完成，未报告问题" : $"重复依赖分析报告 {report.warnings.Count} 条";
        }
        return WriteReport(report, log);
    }

    private static bool WriteReport(SyncReport report, Action<string> log)
    {
        void WriteLines(List<string> lines, string prefix)
        {
            foreach (string line in lines.Take(MaxReportLines))
                log(prefix + line);
            if (lines.Count > MaxReportLines)
                log($"{prefix}另有 {lines.Count - MaxReportLines} 条，完整报告已输出到控制台");
        }

        WriteLines(report.infos, "");
        WriteLines(report.warnings, "警告: ");
        WriteLines(report.errors, "错误: ");
        if (report.infos.Count > MaxReportLines)
            Log.Info(string.Join("\n", report.infos));
        if (report.warnings.Count > MaxReportLines)
            Log.Warning(string.Join("\n", report.warnings));
        if (report.errors.Count > MaxReportLines)
            Log.Error(string.Join("\n", report.errors));
        log(report.summary);
        return report.success;
    }

    public static SyncReport Sync(bool apply = true, bool contentUpdate = false)
    {
        var report = new SyncReport();
        var settings = AddressableAssetSettingsDefaultObject.Settings;
        var config = ResGroupRuleConfig.Load();
        if (settings == null || config == null)
        {
            report.errors.Add(settings == null ? "未找到 Addressables 设置" : "未找到唯一的资源分组规则表");
            return report;
        }

        SyncPlan plan = CreatePlan(config, settings, report, contentUpdate);
        if (!report.success)
        {
            report.summary = $"资源分组校验失败，共 {report.errors.Count} 项错误";
            return report;
        }

        int changedGroups = 0;
        int changedRequests = 0;
        foreach (var pair in plan.groups.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            plan.existingGroups.TryGetValue(pair.Key, out var group);
            if (group == null || GroupLayoutChanged(group, pair.Value))
            {
                changedGroups++;
                report.infos.Add($"{(group == null ? "创建组" : "更新组策略")}: {pair.Key} / {pair.Value.EffectiveDelivery} / {pair.Value.BundleMode}");
            }
            else if (pair.Value.EffectiveDelivery == ResGroupRuleConfig.Delivery.Remote &&
                     config.BundleRequestsChanged(group.GetSchema<BundledAssetGroupSchema>()))
            {
                changedRequests++;
                report.infos.Add($"更新远端请求参数: {pair.Key} / 超时 {config.bundleRequestTimeoutSeconds} 秒 / 重试 {config.bundleRetryCount} 次");
            }
        }

        var edits = plan.entries.Values.Where(desired =>
        {
            if (!plan.existingEntries.TryGetValue(desired.guid, out var current))
            {
                report.infos.Add($"新增: {desired.path} → {desired.group} / {desired.address}");
                return true;
            }
            if (current.parentGroup.Name == desired.group && current.address == desired.address && current.labels.SetEquals(desired.labels))
                return false;
            report.infos.Add($"更新: {desired.path} → {desired.group} / {desired.address} [{string.Join(", ", desired.labels)}]");
            return true;
        }).ToList();

        foreach (string guid in plan.removals)
        {
            var entry = plan.existingEntries[guid];
            string reason = plan.packedSpriteAtlases.TryGetValue(guid, out string atlas)
                ? $"，改用图集 {Path.GetFileNameWithoutExtension(atlas)}"
                : "";
            report.infos.Add($"撤销可寻址条目: {entry.AssetPath} ({entry.parentGroup.Name} / {entry.address}){reason}");
        }

        foreach (string name in plan.groupRemovals)
            report.infos.Add($"删除空组: {name}");

        bool catalogTimeoutChanged = settings.CatalogRequestsTimeout != config.catalogRequestTimeoutSeconds;
        if (catalogTimeoutChanged)
            report.infos.Add($"Catalog 请求超时调整为 {config.catalogRequestTimeoutSeconds} 秒，随主包初始化设置生效");

        report.hasChanges = changedGroups > 0 || changedRequests > 0 || edits.Count > 0 || plan.removals.Count > 0 ||
                            plan.groupRemovals.Count > 0 || !settings.BuildRemoteCatalog ||
                            !settings.DisableCatalogUpdateOnStartup || catalogTimeoutChanged;
        if (apply)
            ApplyPlan(settings, config, plan, edits, report.hasChanges);
        string requestSummary = changedRequests > 0 ? $"{changedRequests} 个组仅调整请求参数，" : "";
        report.summary = $"资源分组{(apply ? "同步" : "预览")}完成: {plan.entries.Count} 条受管资源，{changedGroups} 个组策略变化，{requestSummary}" +
                         $"{edits.Count} 条新增或调整，{plan.removals.Count} 条撤销，{plan.groupRemovals.Count} 个空组删除，{report.warnings.Count} 条警告";
        return report;
    }

    private static SyncPlan CreatePlan(ResGroupRuleConfig config, AddressableAssetSettings settings, SyncReport report, bool contentUpdate)
    {
        var plan = new SyncPlan();
        string root = NormalizePath(config.resourceRoot);
        if (!root.StartsWith("Assets/", StringComparison.Ordinal) || !IsValidFolder(root))
            report.errors.Add($"资源根目录必须是 Assets 下已存在的子目录: {root}");
        if (config.dirRules == null || config.dirRules.Count == 0)
            report.errors.Add("资源分组规则为空，请先配置资源收集目录。");
        if (config.catalogRequestTimeoutSeconds < 0 || config.bundleRequestTimeoutSeconds < 0 ||
            config.bundleRequestTimeoutSeconds > short.MaxValue || config.bundleRetryCount < 0 || config.bundleRetryCount > 128)
            report.errors.Add("请求参数无效，Catalog 超时不能为负，Bundle 超时范围为 0–32767 秒，重试次数为 0–128。");
        if (!report.success)
            return plan;

        var ignoredPaths = config.ignorePaths?.Select(NormalizePath).Where(path => path.Length > 0).ToArray() ?? Array.Empty<string>();
        var rules = ReadDirectoryRules(config, root, report);
        if (!report.success)
            return plan;

        foreach (var group in settings.groups.Where(group => group != null))
        {
            if (!plan.existingGroups.TryAdd(group.Name, group))
                report.errors.Add($"Addressables 组名重复: {group.Name}");
            if (group.Name == BuiltInGroupName)
                continue;
            foreach (var entry in group.entries)
                if (!plan.existingEntries.TryAdd(entry.guid, entry))
                    report.errors.Add($"资源出现在多个 Addressables 组: {entry.AssetPath}");
        }

        string[] folders = { root };
        // 即使规则覆盖整个根目录，编辑器自身的配置也不能作为运行时资源发布。
        var editorConfigs = new HashSet<string>(AssetDatabase.FindAssets("t:ResGroupRuleConfig t:EditorPathConfig", folders));
        foreach (string guid in AssetDatabase.FindAssets("", folders))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (editorConfigs.Contains(guid) || AssetDatabase.IsValidFolder(path) || IsIgnored(path, ignoredPaths))
                continue;

            DirectoryRule rule = FindDirectoryRule(rules, root, path, report, out string groupName);
            if (rule == null)
            {
                if (!plan.existingEntries.ContainsKey(guid))
                    report.warnings.Add($"可寻址入口未被收集规则覆盖: {path}");
                continue;
            }
            if (!IsValidGroupName(groupName) || IsTemporaryGroup(groupName) || groupName == BuiltInGroupName)
            {
                report.errors.Add($"资源目标组无效或受保护: {path} → {groupName}");
                continue;
            }

            string address = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrWhiteSpace(address) || address.Contains('[') || address.Contains(']'))
            {
                report.errors.Add($"资源地址为空或包含保留字符: {path} → {address}");
                continue;
            }

            if (plan.existingEntries.TryGetValue(guid, out var current) && IsProtected(current))
            {
                report.errors.Add($"收集规则命中受保护组中的条目: {path} ({current.parentGroup.Name})");
                continue;
            }

            plan.entries.Add(guid, new PlannedEntry(guid, path, groupName, address, rule.labels, rule.source.packSeparately));
            if (!plan.groups.TryGetValue(groupName, out var groupRule))
                plan.groups.Add(groupName, rule.source);
            else if (groupRule.EffectiveDelivery != rule.source.EffectiveDelivery)
                report.errors.Add($"同一组配置了不同的交付位置: {groupName} ({path})");
            else if (groupRule.BundleMode != rule.source.BundleMode)
                report.errors.Add($"同一组配置了不同的分包策略: {groupName} ({path})");
        }

        FilterPackedSprites(plan);
        // 空目录或忽略规则覆盖了整个根目录时，同样不能把已有条目当成待撤销资源。
        if (plan.entries.Count == 0)
        {
            report.errors.Add("当前规则未收集到任何资源，请检查资源根目录、收集规则和忽略路径。");
            return plan;
        }

        foreach (var pair in plan.existingEntries)
        {
            var entry = pair.Value;
            if (plan.entries.ContainsKey(pair.Key) || plan.removals.Contains(pair.Key) || IsProtected(entry))
                continue;
            string path = entry.AssetPath;
            // 根目录变更后，旧目录和无法确定归属的条目留给项目手动迁移。
            if (!string.IsNullOrEmpty(path) && path.StartsWith(root + "/", StringComparison.Ordinal) && !IsIgnored(path, ignoredPaths))
                plan.removals.Add(pair.Key);
        }

        var defaultGroup = plan.existingGroups.Values.Any(group => group.CanBeSetAsDefault()) ? settings.DefaultGroup : null;
        foreach (var group in plan.existingGroups.Values)
        {
            if (group == defaultGroup || group.ReadOnly || group.Name == BuiltInGroupName || plan.groups.ContainsKey(group.Name))
                continue;
            // 热更构建仍需要旧分组的 GUID 来校验全量发布基线。
            if (contentUpdate && !IsTemporaryGroup(group.Name))
                continue;
            if (group.entries.Count > 0 && group.entries.All(entry => plan.removals.Contains(entry.guid) || plan.entries.ContainsKey(entry.guid)))
                plan.groupRemovals.Add(group.Name);
        }

        ValidateGroups(settings, plan, report, contentUpdate);
        ValidateAddresses(plan, report);
        if (report.success)
            ValidateEntries?.Invoke(plan.entries.Values, report);
        return plan;
    }

    private static void FilterPackedSprites(SyncPlan plan)
    {
        if (EditorSettings.spritePackerMode == SpritePackerMode.Disabled)
            return;

        var atlasPaths = plan.entries.Values.Select(entry => entry.path).ToArray();
        foreach (var (atlas, sources) in ResGroupAtlasCheck.GetAtlasSources(atlasPaths, true))
        {
            foreach (string path in sources)
            {
                string guid = AssetDatabase.AssetPathToGUID(path);
                if (!plan.entries.Remove(guid))
                    continue;
                plan.packedSpriteAtlases.Add(guid, atlas);
            }
        }

        var usedGroups = plan.entries.Values.Select(entry => entry.group).ToHashSet(StringComparer.Ordinal);
        foreach (string group in plan.groups.Keys.Where(group => !usedGroups.Contains(group)).ToArray())
            plan.groups.Remove(group);
    }

    private static Dictionary<string, List<DirectoryRule>> ReadDirectoryRules(ResGroupRuleConfig config, string root, SyncReport report)
    {
        var byDirectory = new Dictionary<string, List<DirectoryRule>>(StringComparer.Ordinal);
        for (int i = 0; i < config.dirRules.Count; i++)
        {
            var rule = config.dirRules[i];
            string dir = NormalizePath(rule?.dir);
            if ((dir != root && !dir.StartsWith(root + "/", StringComparison.Ordinal)) || !IsValidFolder(dir))
            {
                report.errors.Add($"收集目录不存在或不在 {root} 下: {dir}");
                continue;
            }
            if (!rule.subfolderAsGroup && !IsValidGroupName(rule.GetGroupName()))
            {
                report.errors.Add($"目录规则缺少有效目标组: {dir}");
                continue;
            }
            if (!byDirectory.TryGetValue(dir, out var rules))
                byDirectory.Add(dir, rules = new List<DirectoryRule>());
            rules.Add(new DirectoryRule
            {
                index = i, path = dir, source = rule, labels = ParseCsv(rule.labels).AsReadOnly()
            });
        }
        return byDirectory;
    }

    private static DirectoryRule FindDirectoryRule(Dictionary<string, List<DirectoryRule>> rules, string root, string path, SyncReport report, out string groupName)
    {
        DirectoryRule winner = null;
        groupName = null;
        string child = null;
        bool overlaps = false;
        for (string folder = ParentPath(path); folder.Length >= root.Length; folder = ParentPath(folder))
        {
            if (rules.TryGetValue(folder, out var candidates))
            {
                foreach (var rule in candidates)
                {
                    if (rule.source.subfolderAsGroup && child == null)
                        continue;
                    overlaps |= winner != null;
                    if (winner != null && winner.index < rule.index)
                        continue;
                    winner = rule;
                    groupName = rule.source.GetGroupName(child);
                }
            }
            child = Path.GetFileName(folder);
        }
        if (overlaps)
            report.warnings.Add($"命中多条目录规则，采用第 {winner.index + 1} 条 ({winner.path}): {path}");
        return winner;
    }

    private static void ValidateGroups(AddressableAssetSettings settings, SyncPlan plan, SyncReport report, bool contentUpdate)
    {
        var profiles = settings.profileSettings;
        var variables = new HashSet<string>(profiles.GetVariableNames());
        foreach (string path in new[] { "Local.BuildPath", "Local.LoadPath", "Remote.BuildPath", "Remote.LoadPath" })
            if (!variables.Contains(path) || string.IsNullOrWhiteSpace(profiles.GetValueByName(settings.activeProfileId, path)))
                report.errors.Add($"当前 Profile 缺少路径变量: {path}");

        var outputNames = new Dictionary<string, string>();
        foreach (string name in plan.existingGroups.Keys.Concat(plan.groups.Keys).Distinct())
        {
            if (plan.groupRemovals.Contains(name))
                continue;
            string normalized = name.Replace(" ", "").ToLowerInvariant();
            if (outputNames.TryGetValue(normalized, out string other) && (plan.groups.ContainsKey(name) || plan.groups.ContainsKey(other)))
                report.errors.Add($"组名会生成相同的 Bundle 前缀: {name} / {other}");
            else
                outputNames[normalized] = name;
        }

        foreach (var pair in plan.groups)
        {
            if (!plan.existingGroups.TryGetValue(pair.Key, out var group))
                continue;
            if (group.ReadOnly)
                report.errors.Add($"目标组只读: {group.Name}");
            // 仅调整远端请求参数不会改变 Bundle 的交付位置或分包方式。
            if (contentUpdate && GroupLayoutChanged(group, pair.Value))
                report.errors.Add($"分包策略变化需要全量构建: {group.Name}");
        }
    }

    private static void ValidateAddresses(SyncPlan plan, SyncReport report)
    {
        var addresses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddAddress(string address, string path)
        {
            if (string.IsNullOrWhiteSpace(address))
            {
                report.errors.Add($"现有可寻址条目的地址为空: {path}");
                return;
            }
            string expected = Path.GetFileNameWithoutExtension(path);
            if (!string.Equals(address, expected, StringComparison.Ordinal))
                report.errors.Add($"可寻址入口的地址必须与文件名一致: {path} (当前 {address}，应为 {expected})");
            if (addresses.TryGetValue(address, out string other))
                report.errors.Add($"可寻址入口地址全局重名: {address} → {other} | {path}");
            else
                addresses.Add(address, path);
        }

        foreach (var desired in plan.entries.Values)
        {
            AddAddress(desired.address, desired.path);
            labels.UnionWith(desired.labels);
        }

        var expanded = new List<AddressableAssetEntry>();
        foreach (var pair in plan.existingEntries)
        {
            var entry = pair.Value;
            if (plan.entries.ContainsKey(entry.guid) || plan.removals.Contains(entry.guid) || string.IsNullOrEmpty(entry.AssetPath))
                continue;
            var schema = entry.parentGroup.GetSchema<BundledAssetGroupSchema>();
            bool managedGroup = plan.groups.ContainsKey(entry.parentGroup.Name);
            if (!managedGroup && (schema == null || !schema.IncludeInBuild))
                continue;
            if (managedGroup || schema.IncludeLabelsInCatalog)
                labels.UnionWith(entry.labels);
            if (!managedGroup && !schema.IncludeAddressInCatalog)
                continue;
            if (!AssetDatabase.IsValidFolder(entry.AssetPath))
            {
                AddAddress(entry.address, entry.AssetPath);
                continue;
            }
            expanded.Clear();
            entry.GatherAllAssets(expanded, false, true, false);
            foreach (var child in expanded)
                if (!plan.entries.ContainsKey(child.guid))
                    AddAddress(child.address, child.AssetPath);
        }

        // Catalog 查询和 Unload 都使用字符串键，地址和标签同名会混淆单个资源与整个集合。
        foreach (string label in labels)
            if (addresses.TryGetValue(label, out var path))
                report.errors.Add($"资源标签与地址重名: {label} → {path}");
    }

    private static void ApplyPlan(AddressableAssetSettings settings, ResGroupRuleConfig config, SyncPlan plan, List<PlannedEntry> edits, bool changed)
    {
        EnsureGlobalSettings(settings, config);
        var labels = new HashSet<string>(settings.GetLabels());
        foreach (string label in plan.entries.Values.SelectMany(desired => desired.labels))
        {
            if (!labels.Add(label))
                continue;
            settings.AddLabel(label, false);
            changed = true;
        }

        foreach (var pair in plan.groups.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            if (!plan.existingGroups.TryGetValue(pair.Key, out var group))
            {
                group = settings.CreateGroup(pair.Key, false, false, false, null,
                    typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
                plan.existingGroups.Add(pair.Key, group);
            }
            ApplyGroupPolicy(group, pair.Value, config);
        }

        foreach (string guid in plan.removals)
            settings.RemoveAssetEntry(guid, false);

        foreach (var desired in edits)
        {
            var group = plan.existingGroups[desired.group];
            if (!plan.existingEntries.TryGetValue(desired.guid, out var entry) || entry.parentGroup != group)
                entry = settings.CreateOrMoveEntry(desired.guid, group, false, false);
            if (entry.address != desired.address)
                entry.SetAddress(desired.address, false);
            SyncLabels(entry, desired.labels);
        }

        foreach (string name in plan.groupRemovals)
        {
            var group = plan.existingGroups[name];
            if (group.entries.Count == 0)
                settings.RemoveGroup(group);
        }

        if (changed)
        {
            settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true, false);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
        }
    }

    private static void EnsureGlobalSettings(AddressableAssetSettings settings, ResGroupRuleConfig config)
    {
        if (!settings.BuildRemoteCatalog)
        {
            settings.profileSettings.CreateValue("CatalogRemoteBuildPath", "[Remote.BuildPath]/catalog");
            settings.profileSettings.CreateValue("CatalogRemoteLoadPath", "[Remote.LoadPath]/catalog");
            settings.RemoteCatalogBuildPath.SetVariableByName(settings, "CatalogRemoteBuildPath");
            settings.RemoteCatalogLoadPath.SetVariableByName(settings, "CatalogRemoteLoadPath");
            settings.BuildRemoteCatalog = true;
        }
        settings.DisableCatalogUpdateOnStartup = true;
        settings.CatalogRequestsTimeout = config.catalogRequestTimeoutSeconds;
    }

    private static bool GroupLayoutChanged(AddressableAssetGroup group, ResGroupRuleConfig.DirRule rule)
    {
        var schema = group.GetSchema<BundledAssetGroupSchema>();
        var update = group.GetSchema<ContentUpdateGroupSchema>();
        var delivery = rule.EffectiveDelivery;
        string location = delivery == ResGroupRuleConfig.Delivery.Remote ? "Remote" : "Local";
        return schema == null || update == null || schema.BundleMode != rule.BundleMode
               || update.StaticContent != (delivery == ResGroupRuleConfig.Delivery.Local)
               || schema.BuildPath.GetName(group.Settings) != location + ".BuildPath"
               || schema.LoadPath.GetName(group.Settings) != location + ".LoadPath"
               || schema.BundleNaming != BundledAssetGroupSchema.BundleNamingStyle.AppendHash
               || !schema.IncludeInBuild || !schema.IncludeAddressInCatalog || !schema.IncludeLabelsInCatalog || schema.IncludeGUIDInCatalog
               || schema.InternalIdNamingMode != BundledAssetGroupSchema.AssetNamingMode.Filename;
    }

    private static void ApplyGroupPolicy(AddressableAssetGroup group, ResGroupRuleConfig.DirRule rule, ResGroupRuleConfig config)
    {
        var schema = group.GetSchema<BundledAssetGroupSchema>();
        if (schema == null)
            schema = group.AddSchema<BundledAssetGroupSchema>();
        var update = group.GetSchema<ContentUpdateGroupSchema>();
        if (update == null)
            update = group.AddSchema<ContentUpdateGroupSchema>();
        var delivery = rule.EffectiveDelivery;
        string location = delivery == ResGroupRuleConfig.Delivery.Remote ? "Remote" : "Local";
        if (schema.BuildPath.GetName(group.Settings) != location + ".BuildPath")
        {
            schema.BuildPath.SetVariableByName(group.Settings, location + ".BuildPath");
            EditorUtility.SetDirty(schema);
        }
        if (schema.LoadPath.GetName(group.Settings) != location + ".LoadPath")
        {
            schema.LoadPath.SetVariableByName(group.Settings, location + ".LoadPath");
            EditorUtility.SetDirty(schema);
        }
        if (delivery == ResGroupRuleConfig.Delivery.Remote)
            config.ApplyBundleRequests(schema);
        schema.BundleMode = rule.BundleMode;
        schema.BundleNaming = BundledAssetGroupSchema.BundleNamingStyle.AppendHash;
        update.StaticContent = delivery == ResGroupRuleConfig.Delivery.Local;
        schema.IncludeInBuild = true;
        schema.IncludeAddressInCatalog = true;
        schema.IncludeLabelsInCatalog = true;
        schema.IncludeGUIDInCatalog = false;
        if (schema.InternalIdNamingMode != BundledAssetGroupSchema.AssetNamingMode.Filename)
            schema.InternalIdNamingMode = BundledAssetGroupSchema.AssetNamingMode.Filename;
    }

    private static void SyncLabels(AddressableAssetEntry entry, IReadOnlyList<string> labels)
    {
        var wanted = new HashSet<string>(labels);
        foreach (string label in entry.labels.ToArray())
            if (!wanted.Remove(label))
                entry.SetLabel(label, false, true, false);
        foreach (string label in labels)
            if (wanted.Contains(label))
                entry.SetLabel(label, true, true, false);
    }

    private static bool IsProtected(AddressableAssetEntry entry)
    {
        return entry.ReadOnly || entry.parentGroup.ReadOnly;
    }

    private static bool IsTemporaryGroup(string name) => name.StartsWith(ResGroupRuleConfig.ContentUpdateGroupPrefix, StringComparison.Ordinal);
    private static bool IsValidGroupName(string name) => !string.IsNullOrWhiteSpace(name) && name == name.Trim() && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.Contains('\\');

    private static bool IsValidFolder(string path)
    {
        // AssetDatabase 在部分平台忽略大小写或解析相对路径，收集与清理必须使用同一条规范路径。
        return !path.Split('/').Any(part => part.Length == 0 || part == "." || part == "..") &&
               AssetDatabase.IsValidFolder(path) && AssetDatabase.GUIDToAssetPath(AssetDatabase.AssetPathToGUID(path)) == path;
    }

    private static string NormalizePath(string path) => (path ?? "").Trim().Replace('\\', '/').TrimEnd('/');
    private static string ParentPath(string path)
    {
        int separator = path.LastIndexOf('/');
        return separator < 0 ? "" : path.Substring(0, separator);
    }
    private static bool IsIgnored(string path, string[] ignored) => ignored.Any(prefix => path == prefix || path.StartsWith(prefix + "/", StringComparison.Ordinal));

    private static List<string> ParseCsv(string value)
    {
        return (value ?? "").Split(new[] { ',', ';', '，', '；' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(item => item.Trim()).Where(item => item.Length > 0).Distinct()
            .OrderBy(item => item, StringComparer.Ordinal).ToList();
    }
}
