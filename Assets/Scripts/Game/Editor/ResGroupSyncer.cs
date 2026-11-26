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
    private const string ResRoot = "Assets/Res";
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

    private class DesiredEntry
    {
        public string guid;
        public string path;
        public string group;
        public string address;
        public List<string> labels;
    }

    private class DirectoryRule
    {
        public int index;
        public string path;
        public ResGroupRuleConfig.DirRule source;
        public HashSet<string> extensions;
        public List<string> labels;
    }

    private class SyncPlan
    {
        public readonly Dictionary<string, DesiredEntry> entries = new Dictionary<string, DesiredEntry>();
        public readonly Dictionary<string, ResGroupRuleConfig.GroupRule> groups = new Dictionary<string, ResGroupRuleConfig.GroupRule>();
        public readonly Dictionary<string, AddressableAssetGroup> existingGroups = new Dictionary<string, AddressableAssetGroup>();
        public readonly Dictionary<string, AddressableAssetEntry> existingEntries = new Dictionary<string, AddressableAssetEntry>();
        public readonly HashSet<string> removals = new HashSet<string>();
    }

    public static bool SyncAndReport(Action<string> log, bool apply = true, bool contentUpdate = false)
    {
        return WriteReport(Sync(apply, contentUpdate), log);
    }

    public static bool AnalyzeAndReport(Action<string> log)
    {
        var report = Sync(false);
        if (report.success && report.hasChanges)
        {
            report.summary = "分组配置有待应用的差异，请同步后再分析实际分包";
        }
        else if (report.success)
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            var rule = new CheckBundleDupeDependencies();
            var issues = rule.RefreshAnalysis(settings)
                .Where(result => !result.resultName.Contains("No issues found"))
                .Select(result => result.resultName)
                .ToList();
            report.warnings.AddRange(issues);
            report.summary = issues.Count == 0 ? "重复依赖分析完成，未报告问题" : $"重复依赖分析报告 {issues.Count} 条";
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
        foreach (var pair in plan.groups.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            plan.existingGroups.TryGetValue(pair.Key, out var group);
            if (group == null || GroupNeedsUpdate(group, pair.Value))
            {
                changedGroups++;
                report.infos.Add($"{(group == null ? "创建组" : "更新组策略")}: {pair.Key} / {pair.Value.bundleMode}");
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
            report.infos.Add($"撤销: {entry.parentGroup.Name} / {entry.address}");
        }

        report.hasChanges = changedGroups > 0 || edits.Count > 0 || plan.removals.Count > 0 || !settings.BuildRemoteCatalog;
        if (apply)
            ApplyPlan(settings, plan, edits, changedGroups);
        report.summary = $"资源分组{(apply ? "同步" : "预览")}完成: {plan.entries.Count} 条受管资源，{changedGroups} 个组策略变化，" +
                         $"{edits.Count} 条新增或调整，{plan.removals.Count} 条撤销，{report.warnings.Count} 条警告";
        return report;
    }

    private static SyncPlan CreatePlan(ResGroupRuleConfig config, AddressableAssetSettings settings, SyncReport report, bool contentUpdate)
    {
        var plan = new SyncPlan();
        var protectedGroups = new HashSet<string>(config.unmanagedGroups, StringComparer.Ordinal)
        {
            ResGroupRuleConfig.BuiltInGroupName
        };
        var ignoredPaths = config.ignorePaths.Select(NormalizePath).Where(path => path.Length > 0).ToArray();
        var exceptions = ReadExceptions(config, ignoredPaths, report);
        var rules = ReadDirectoryRules(config, report);
        var groupRules = ReadGroupRules(config, report);
        var entryExtensions = new HashSet<string>(rules.Values.SelectMany(list => list).SelectMany(rule => rule.extensions), StringComparer.OrdinalIgnoreCase);
        if (!report.success)
            return plan;

        foreach (var group in settings.groups.Where(group => group != null))
        {
            if (!plan.existingGroups.TryAdd(group.Name, group))
                report.errors.Add($"Addressables 组名重复: {group.Name}");
            if (group.Name == ResGroupRuleConfig.BuiltInGroupName)
                continue;
            foreach (var entry in group.entries)
                if (!plan.existingEntries.TryAdd(entry.guid, entry))
                    report.errors.Add($"资源出现在多个 Addressables 组: {entry.AssetPath}");
        }

        foreach (string guid in AssetDatabase.FindAssets("", new[] { ResRoot }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetDatabase.IsValidFolder(path) || IsIgnored(path, ignoredPaths))
                continue;

            exceptions.TryGetValue(guid, out var exception);
            if (exception != null && exception.unmanage)
            {
                if (plan.existingEntries.TryGetValue(guid, out var entry))
                {
                    if (IsProtected(entry, protectedGroups))
                        report.errors.Add($"撤销规则命中受保护组: {path} ({entry.parentGroup.Name})");
                    else
                        plan.removals.Add(guid);
                }
                for (string folder = ParentPath(path); folder.Length > 0; folder = ParentPath(folder))
                {
                    if (plan.existingEntries.ContainsKey(AssetDatabase.AssetPathToGUID(folder)))
                    {
                        report.errors.Add($"撤销后仍会被目录条目收集: {path} ({folder})");
                        break;
                    }
                }
                continue;
            }

            DirectoryRule rule = FindDirectoryRule(rules, path, report, out string groupName);
            if (rule == null && exception == null)
            {
                if (!plan.existingEntries.ContainsKey(guid) && entryExtensions.Contains(Path.GetExtension(path)))
                    report.warnings.Add($"可寻址入口未被收集规则覆盖: {path}");
                continue;
            }
            groupName = UseOverride(exception?.groupOverride, groupName);
            if (!IsValidGroupName(groupName) || IsTemporaryGroup(groupName) || protectedGroups.Contains(groupName))
            {
                report.errors.Add($"资源目标组无效或受保护: {path} → {groupName}");
                continue;
            }

            string relativePath = path.Substring(ResRoot.Length + 1);
            string address = rule?.source.addressMode == ResGroupRuleConfig.AddressMode.RelativeToResRoot
                ? Path.ChangeExtension(relativePath, null)
                : Path.GetFileNameWithoutExtension(path);
            address = UseOverride(exception?.addressOverride, address);
            if (string.IsNullOrWhiteSpace(address) || address.Contains('[') || address.Contains(']'))
            {
                report.errors.Add($"资源地址为空或包含保留字符: {path} → {address}");
                continue;
            }

            if (plan.existingEntries.TryGetValue(guid, out var current) && IsProtected(current, protectedGroups))
            {
                report.errors.Add($"收集规则命中受保护组中的条目: {path} ({current.parentGroup.Name})");
                continue;
            }

            var labels = string.IsNullOrWhiteSpace(exception?.labelsOverride) ? rule?.labels : ParseCsv(exception.labelsOverride);
            plan.entries.Add(guid, new DesiredEntry { guid = guid, path = path, group = groupName, address = address, labels = labels ?? new List<string>() });
            if (!plan.groups.ContainsKey(groupName))
                plan.groups.Add(groupName, ResolveGroupRule(groupRules, groupName));
        }

        foreach (var pair in plan.existingEntries)
        {
            var entry = pair.Value;
            if (plan.entries.ContainsKey(pair.Key) || plan.removals.Contains(pair.Key) || IsProtected(entry, protectedGroups))
                continue;
            string path = entry.AssetPath;
            if (string.IsNullOrEmpty(path))
            {
                if (plan.groups.ContainsKey(entry.parentGroup.Name) || IsTemporaryGroup(entry.parentGroup.Name))
                    plan.removals.Add(pair.Key);
            }
            else if (path.StartsWith(ResRoot + "/", StringComparison.Ordinal) && !IsIgnored(path, ignoredPaths))
            {
                report.warnings.Add($"保留未命中规则的现有条目: {path} ({entry.parentGroup.Name})");
            }
        }

        ValidateGroups(settings, plan, report, contentUpdate);
        ValidateAddresses(plan, report);
        return plan;
    }

    private static string UseOverride(string value, string fallback)
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private static Dictionary<string, ResGroupRuleConfig.ExceptionRule> ReadExceptions(ResGroupRuleConfig config, string[] ignoredPaths, SyncReport report)
    {
        var entries = new Dictionary<string, ResGroupRuleConfig.ExceptionRule>();
        foreach (var exception in config.exceptions)
        {
            string path = exception?.asset == null ? "" : AssetDatabase.GetAssetPath(exception.asset);
            if (!path.StartsWith(ResRoot + "/", StringComparison.Ordinal) || !AssetDatabase.IsMainAsset(exception.asset) || AssetDatabase.IsValidFolder(path))
                report.errors.Add($"单资源例外必须引用 Res 下的主资源: {path}");
            else if (IsIgnored(path, ignoredPaths))
                report.errors.Add($"单资源例外与忽略路径冲突: {path}");
            else if (!entries.TryAdd(AssetDatabase.AssetPathToGUID(path), exception))
                report.errors.Add($"单资源例外重复: {path}");
        }
        return entries;
    }

    private static Dictionary<string, List<DirectoryRule>> ReadDirectoryRules(ResGroupRuleConfig config, SyncReport report)
    {
        var byDirectory = new Dictionary<string, List<DirectoryRule>>(StringComparer.Ordinal);
        for (int i = 0; i < config.dirRules.Count; i++)
        {
            var rule = config.dirRules[i];
            string dir = NormalizePath(rule?.dir);
            if ((dir != ResRoot && !dir.StartsWith(ResRoot + "/", StringComparison.Ordinal)) || !AssetDatabase.IsValidFolder(dir))
            {
                report.errors.Add($"收集目录不存在或不在 {ResRoot} 下: {dir}");
                continue;
            }
            if (!rule.subfolderAsGroup && !IsValidGroupName(rule.group?.Trim()))
            {
                report.errors.Add($"目录规则缺少有效目标组: {dir}");
                continue;
            }
            if (!byDirectory.TryGetValue(dir, out var rules))
                byDirectory.Add(dir, rules = new List<DirectoryRule>());
            rules.Add(new DirectoryRule
            {
                index = i, path = dir, source = rule, labels = ParseCsv(rule.labels),
                extensions = new HashSet<string>(ParseCsv(rule.extensions).Select(ext => "." + ext.TrimStart('.')), StringComparer.OrdinalIgnoreCase)
            });
        }
        return byDirectory;
    }

    private static DirectoryRule FindDirectoryRule(Dictionary<string, List<DirectoryRule>> rules, string path, SyncReport report, out string groupName)
    {
        DirectoryRule winner = null;
        groupName = null;
        string child = null;
        string extension = Path.GetExtension(path);
        bool overlaps = false;
        for (string folder = ParentPath(path); folder.Length >= ResRoot.Length; folder = ParentPath(folder))
        {
            if (rules.TryGetValue(folder, out var candidates))
            {
                foreach (var rule in candidates)
                {
                    if ((rule.source.subfolderAsGroup && child == null) ||
                        (rule.extensions.Count != 0 && !rule.extensions.Contains(extension)))
                        continue;
                    overlaps |= winner != null;
                    if (winner != null && winner.index < rule.index)
                        continue;
                    winner = rule;
                    groupName = rule.source.subfolderAsGroup
                        ? (rule.source.groupNamePrefix + child).Trim()
                        : rule.source.group.Trim();
                }
            }
            child = Path.GetFileName(folder);
        }
        if (overlaps)
            report.warnings.Add($"命中多条目录规则，采用第 {winner.index + 1} 条 ({winner.path}): {path}");
        return winner;
    }

    private static List<ResGroupRuleConfig.GroupRule> ReadGroupRules(ResGroupRuleConfig config, SyncReport report)
    {
        var rules = new List<ResGroupRuleConfig.GroupRule>();
        var keys = new HashSet<(string, bool)>();
        foreach (var rule in config.groupRules)
        {
            if (!IsValidGroupName(rule?.name) || !Enum.IsDefined(typeof(BundledAssetGroupSchema.BundlePackingMode), rule.bundleMode))
                report.errors.Add($"组策略无效: {rule?.name}");
            else if (!keys.Add((rule.name, rule.matchPrefix)))
                report.errors.Add($"组策略重复: {rule.name}");
            else
                rules.Add(rule);
        }
        return rules.OrderBy(rule => rule.matchPrefix).ThenByDescending(rule => rule.name.Length).ToList();
    }

    private static ResGroupRuleConfig.GroupRule ResolveGroupRule(List<ResGroupRuleConfig.GroupRule> rules, string groupName)
    {
        return rules.FirstOrDefault(rule => rule.matchPrefix ? groupName.StartsWith(rule.name, StringComparison.Ordinal) : groupName == rule.name)
               ?? new ResGroupRuleConfig.GroupRule { preventUpdates = !IsRemoteGroup(groupName) };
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
            if (contentUpdate && GroupNeedsUpdate(group, pair.Value))
                report.errors.Add($"分包策略变化需要全量构建: {group.Name}");
        }
    }

    private static void ValidateAddresses(SyncPlan plan, SyncReport report)
    {
        var addresses = new Dictionary<string, string>(StringComparer.Ordinal);
        void AddAddress(string address, string path)
        {
            if (string.IsNullOrWhiteSpace(address))
            {
                report.errors.Add($"现有可寻址条目的地址为空: {path}");
                return;
            }
            if (addresses.TryGetValue(address, out string other))
                report.errors.Add($"地址重名: {address} → {other} | {path}");
            else
                addresses.Add(address, path);
        }

        foreach (var desired in plan.entries.Values)
            AddAddress(desired.address, desired.path);

        var expanded = new List<AddressableAssetEntry>();
        foreach (var pair in plan.existingEntries)
        {
            var entry = pair.Value;
            if (plan.entries.ContainsKey(entry.guid) || plan.removals.Contains(entry.guid) || string.IsNullOrEmpty(entry.AssetPath))
                continue;
            var schema = entry.parentGroup.GetSchema<BundledAssetGroupSchema>();
            if (!plan.groups.ContainsKey(entry.parentGroup.Name) && (schema == null || !schema.IncludeInBuild || !schema.IncludeAddressInCatalog))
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
    }

    private static void ApplyPlan(AddressableAssetSettings settings, SyncPlan plan, List<DesiredEntry> edits, int changedGroups)
    {
        bool changed = EnsureGlobalSettings(settings) || changedGroups > 0 || edits.Count > 0 || plan.removals.Count > 0;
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
            ApplyGroupPolicy(group, pair.Value);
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

        foreach (var group in plan.existingGroups.Values.Where(group => IsTemporaryGroup(group.Name) && group.entries.Count == 0 && group != settings.DefaultGroup && !group.ReadOnly))
        {
            settings.RemoveGroup(group);
            changed = true;
        }

        if (changed)
        {
            settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true, false);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
        }
    }

    private static bool EnsureGlobalSettings(AddressableAssetSettings settings)
    {
        if (settings.BuildRemoteCatalog)
            return false;
        settings.profileSettings.CreateValue("CatalogRemoteBuildPath", "[Remote.BuildPath]/catalog");
        settings.profileSettings.CreateValue("CatalogRemoteLoadPath", "[Remote.LoadPath]/catalog");
        settings.RemoteCatalogBuildPath.SetVariableByName(settings, "CatalogRemoteBuildPath");
        settings.RemoteCatalogLoadPath.SetVariableByName(settings, "CatalogRemoteLoadPath");
        settings.BuildRemoteCatalog = true;
        settings.DisableCatalogUpdateOnStartup = true;
        settings.CatalogRequestsTimeout = 5;
        return true;
    }

    private static bool GroupNeedsUpdate(AddressableAssetGroup group, ResGroupRuleConfig.GroupRule policy)
    {
        var schema = group.GetSchema<BundledAssetGroupSchema>();
        var update = group.GetSchema<ContentUpdateGroupSchema>();
        string location = IsRemoteGroup(group.Name) ? "Remote" : "Local";
        return schema == null || update == null || schema.BundleMode != policy.bundleMode || update.StaticContent != policy.preventUpdates
               || schema.BuildPath.GetName(group.Settings) != location + ".BuildPath"
               || schema.LoadPath.GetName(group.Settings) != location + ".LoadPath"
               || schema.BundleNaming != BundledAssetGroupSchema.BundleNamingStyle.AppendHash
               || !schema.IncludeInBuild || !schema.IncludeAddressInCatalog || !schema.IncludeLabelsInCatalog || schema.IncludeGUIDInCatalog
               || schema.InternalIdNamingMode != BundledAssetGroupSchema.AssetNamingMode.Filename;
    }

    private static void ApplyGroupPolicy(AddressableAssetGroup group, ResGroupRuleConfig.GroupRule policy)
    {
        var schema = group.GetSchema<BundledAssetGroupSchema>();
        if (schema == null)
            schema = group.AddSchema<BundledAssetGroupSchema>();
        var update = group.GetSchema<ContentUpdateGroupSchema>();
        if (update == null)
            update = group.AddSchema<ContentUpdateGroupSchema>();
        string location = IsRemoteGroup(group.Name) ? "Remote" : "Local";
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
        schema.BundleMode = policy.bundleMode;
        schema.BundleNaming = BundledAssetGroupSchema.BundleNamingStyle.AppendHash;
        update.StaticContent = policy.preventUpdates;
        schema.IncludeInBuild = true;
        schema.IncludeAddressInCatalog = true;
        schema.IncludeLabelsInCatalog = true;
        schema.IncludeGUIDInCatalog = false;
        if (schema.InternalIdNamingMode != BundledAssetGroupSchema.AssetNamingMode.Filename)
            schema.InternalIdNamingMode = BundledAssetGroupSchema.AssetNamingMode.Filename;
    }

    private static void SyncLabels(AddressableAssetEntry entry, List<string> labels)
    {
        var wanted = new HashSet<string>(labels);
        foreach (string label in entry.labels.ToArray())
            if (!wanted.Remove(label))
                entry.SetLabel(label, false, true, false);
        foreach (string label in labels)
            if (wanted.Contains(label))
                entry.SetLabel(label, true, true, false);
    }

    private static bool IsProtected(AddressableAssetEntry entry, HashSet<string> protectedGroups)
    {
        return entry.ReadOnly || entry.parentGroup.ReadOnly || protectedGroups.Contains(entry.parentGroup.Name);
    }

    private static bool IsTemporaryGroup(string name) => name.StartsWith(ResGroupRuleConfig.ContentUpdateGroupPrefix, StringComparison.Ordinal);
    private static bool IsRemoteGroup(string name) => name.StartsWith("Remote_", StringComparison.OrdinalIgnoreCase);
    private static bool IsValidGroupName(string name) => !string.IsNullOrWhiteSpace(name) && name == name.Trim() && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.Contains('\\');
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
