using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

internal static class ResBundleRelease
{
    [Serializable]
    private class CatalogPaths
    {
        public string[] m_InternalIds = null;
        public string[] m_InternalIdPrefixes = null;
    }

    [Serializable]
    private class BaselineLayout
    {
        public string version;
        public string[] hotDlls;
        public GroupLayout[] groups;
    }

    [Serializable]
    private class GroupLayout
    {
        public string guid;
        public string name;
        public int bundleMode;
        public int bundleNaming;
        public bool preventUpdates;
        public string buildPathVariable;
        public string loadPathVariable;
    }

    internal const string LayoutVersion = "module-layout-6";

    private const string StateFileName = "addressables_content_state.bin";
    private const string LayoutFileName = "group-layout.json";

    public static string GetBaselinePath(AddressableAssetSettings settings)
    {
        return Path.GetFullPath(Path.Combine("Builds", "AddressablesBaselines",
            EditorUserBuildSettings.activeBuildTarget.ToString(), settings.activeProfileId,
            SafeFileName(settings.PlayerBuildVersion), StateFileName));
    }

    public static (string path, AddressablesContentState state) LoadBaseline(AddressableAssetSettings settings)
    {
        string path = GetBaselinePath(settings);
        var state = ReadState(path, settings);
        if (state.playerVersion != settings.PlayerBuildVersion && !string.IsNullOrEmpty(settings.OverridePlayerVersion))
            throw new InvalidOperationException($"热更基线 Catalog 版本不匹配: {state.playerVersion} / {settings.PlayerBuildVersion}");
        return (path, state);
    }

    public static AddressablesContentState ReadState(string path, AddressableAssetSettings settings)
    {
        RequireFile(path);
        var state = ContentUpdateScript.LoadContentState(path);
        if (state == null || string.IsNullOrEmpty(state.playerVersion) || state.cachedInfos == null || state.cachedBundles == null)
            throw new InvalidDataException($"无效的 Addressables 基线: {path}");
        if (state.remoteCatalogLoadPath != settings.RemoteCatalogLoadPath.GetValue(settings))
            throw new InvalidOperationException("当前 Profile 的 Catalog 加载路径与发布基线不一致");
        return state;
    }

    public static void ValidatePlayerDlls(AddressableAssetSettings settings)
    {
        string path = GetBaselinePath(settings);
        if (File.Exists(path))
            ReadLayout(path);
    }

    private static BaselineLayout ReadLayout(string baselinePath)
    {
        string path = Path.Combine(Path.GetDirectoryName(baselinePath), LayoutFileName);
        RequireFile(path);
        var baseline = JsonUtility.FromJson<BaselineLayout>(File.ReadAllText(path));
        if (baseline?.groups == null || baseline.version != LayoutVersion)
            throw new InvalidDataException($"无效的分包基线: {path}");
        // 主包内的 Launch 按固定顺序加载 DLL，热更资源无法替换这份清单。
        if (baseline.hotDlls != null && !baseline.hotDlls.SequenceEqual(LaunchConfig.HotDlls))
            throw new InvalidOperationException("HotDlls 与主包基线不一致，请先构建新 Bundle，再构建安装包");
        return baseline;
    }

    public static void ValidateLayout(AddressableAssetSettings settings, string baselinePath)
    {
        var baseline = ReadLayout(baselinePath);
        var current = CaptureLayout(settings, true).groups.ToDictionary(group => group.guid);
        foreach (var group in baseline.groups)
        {
            if (!current.TryGetValue(group.guid, out var live))
                throw new InvalidOperationException($"基线中的组已删除或重建，需要全量构建: {group.name}");
            if (live.name != group.name || live.bundleMode != group.bundleMode || live.bundleNaming != group.bundleNaming
                || live.preventUpdates != group.preventUpdates || live.buildPathVariable != group.buildPathVariable
                || live.loadPathVariable != group.loadPathVariable)
                throw new InvalidOperationException($"组策略与发布基线不一致，需要全量构建: {group.name}");
        }
    }

    public static string GetAotArchivePath(string baselinePath)
    {
        return Path.Combine(Path.GetDirectoryName(baselinePath), "Aot");
    }

    public static void ArchiveBaseline(AddressableAssetSettings settings, string sourcePath, string dllDirectory)
    {
        string path = GetBaselinePath(settings);
        string folder = Path.GetDirectoryName(path);
        string aotArchive = GetAotArchivePath(path);
        Directory.CreateDirectory(aotArchive);
        foreach (string assembly in LaunchConfig.AotDlls)
            File.Copy(Path.Combine(dllDirectory, assembly + ".bytes"), Path.Combine(aotArchive, assembly), true);

        string layout = JsonUtility.ToJson(CaptureLayout(settings), true);
        string stagedLayout = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(stagedLayout, layout);
            CommitFilePair(sourcePath, path, stagedLayout, Path.Combine(folder, LayoutFileName));
        }
        finally
        {
            File.Delete(stagedLayout);
        }
    }

    private static BaselineLayout CaptureLayout(AddressableAssetSettings settings, bool includeEmptyGroups = false)
    {
        var groups = new List<GroupLayout>();
        foreach (var group in settings.groups)
        {
            if (group == null || (!includeEmptyGroups && group.entries.Count == 0) || group.Name.StartsWith(ResGroupRuleConfig.ContentUpdateGroupPrefix, StringComparison.Ordinal))
                continue;
            var schema = group.GetSchema<BundledAssetGroupSchema>();
            if (schema == null || !schema.IncludeInBuild)
                continue;
            groups.Add(new GroupLayout
            {
                guid = group.Guid,
                name = group.Name,
                bundleMode = (int)schema.BundleMode,
                bundleNaming = (int)schema.BundleNaming,
                preventUpdates = group.GetSchema<ContentUpdateGroupSchema>()?.StaticContent ?? false,
                buildPathVariable = schema.BuildPath.GetName(settings),
                loadPathVariable = schema.LoadPath.GetName(settings)
            });
        }
        return new BaselineLayout
        {
            version = LayoutVersion,
            hotDlls = LaunchConfig.HotDlls.ToArray(),
            groups = groups.OrderBy(group => group.name, StringComparer.Ordinal).ToArray()
        };
    }

    public static void Publish(AddressableAssetSettings settings, AddressablesPlayerBuildResult result, string playerVersion, string remotePath)
    {
        if (result == null || !string.IsNullOrEmpty(result.Error))
            throw new InvalidOperationException(result?.Error ?? "Addressables 未返回构建结果");
        if (string.IsNullOrWhiteSpace(remotePath))
            throw new InvalidOperationException("请配置服务器目录");

        string profile = settings.activeProfileId;
        var profiles = settings.profileSettings;
        string buildRoot = Path.GetFullPath(profiles.EvaluateString(profile, profiles.GetValueByName(profile, "Remote.BuildPath")));
        string loadRoot = profiles.EvaluateString(profile, profiles.GetValueByName(profile, "Remote.LoadPath")).TrimEnd('/') + "/";
        string catalogRoot = Path.GetFullPath(settings.RemoteCatalogBuildPath.GetValue(settings));
        string destination = Path.GetFullPath(Path.Combine(remotePath, EditorUserBuildSettings.activeBuildTarget.ToString()));
        if (PathEquals(buildRoot, destination) || IsBelow(buildRoot, destination) || IsBelow(destination, buildRoot))
            throw new InvalidOperationException("服务器目录必须独立于 Bundle 构建目录");

        string catalogName = "catalog_" + SafeFileName(playerVersion);
        string catalog = Path.Combine(catalogRoot, catalogName + ".json");
        string hash = Path.Combine(catalogRoot, catalogName + ".hash");
        var builtFiles = new HashSet<string>(result.FileRegistry?.GetFilePaths().Select(Path.GetFullPath) ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
        if (!builtFiles.Contains(catalog) || !builtFiles.Contains(hash))
            throw new InvalidDataException("本次构建未登记远程 Catalog 和 Hash，已拦截发布");
        RequireFile(catalog);
        RequireFile(hash);

        var bundlePaths = GetBundlePaths(catalog, loadRoot);
        string catalogRelative = RelativePath(buildRoot, catalog);
        string hashRelative = RelativePath(buildRoot, hash);
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        using var publishLock = new FileStream(destination + ".publish.lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var bundles = new List<(string source, string target)>();
        foreach (string path in bundlePaths)
        {
            string source = Path.GetFullPath(Path.Combine(buildRoot, path));
            string target = Path.GetFullPath(Path.Combine(destination, path));
            if (!IsBelow(buildRoot, source) || !IsBelow(destination, target))
                throw new InvalidDataException($"Catalog 中的 Bundle 路径越界: {path}");

            // 内容更新可以继续引用上一次发布的 Bundle，构建机未必持有本地副本。
            if (File.Exists(target) && new FileInfo(target).Length > 0 &&
                (!File.Exists(source) || new FileInfo(source).Length == new FileInfo(target).Length))
                continue;
            RequireFile(source);
            bundles.Add((source, target));
        }

        foreach (var bundle in bundles)
            CopyAtomically(bundle.source, bundle.target);
        var catalogHash = SafeFileName(File.ReadAllText(hash).Trim());
        var release = Path.GetFullPath(Path.Combine("Builds", "AddressablesReleases",
            EditorUserBuildSettings.activeBuildTarget.ToString(), profile, SafeFileName(playerVersion), catalogHash));
        CommitFilePair(catalog, Path.Combine(release, catalogRelative), hash, Path.Combine(release, hashRelative));
        CommitFilePair(catalog, Path.Combine(destination, catalogRelative), hash, Path.Combine(destination, hashRelative));
    }

    private static HashSet<string> GetBundlePaths(string catalog, string loadRoot)
    {
        var data = JsonUtility.FromJson<CatalogPaths>(File.ReadAllText(catalog));
        if (data?.m_InternalIds == null)
            throw new InvalidDataException($"无法读取远程 Catalog: {catalog}");

        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (string internalId in data.m_InternalIds)
        {
            if (string.IsNullOrEmpty(internalId))
                continue;
            string id = internalId;
            int separator = id.LastIndexOf('#');
            if (separator >= 0 && data.m_InternalIdPrefixes?.Length > 0 && int.TryParse(id.Substring(0, separator), out int index))
            {
                if (index < 0 || index >= data.m_InternalIdPrefixes.Length)
                    throw new InvalidDataException($"Catalog 中的路径前缀无效: {internalId}");
                id = data.m_InternalIdPrefixes[index] + id.Substring(separator + 1);
            }
            if (id.StartsWith(loadRoot, StringComparison.Ordinal) && id.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase))
                paths.Add(Uri.UnescapeDataString(id.Substring(loadRoot.Length)));
        }
        return paths;
    }

    private static void CommitFilePair(string first, string firstTarget, string second, string secondTarget)
    {
        string id = Guid.NewGuid().ToString("N");
        string stagedFirst = firstTarget + "." + id + ".tmp";
        string stagedSecond = secondTarget + "." + id + ".tmp";
        string backupFirst = firstTarget + "." + id + ".bak";
        bool hadFirst = File.Exists(firstTarget);
        bool firstCommitted = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(firstTarget));
            Directory.CreateDirectory(Path.GetDirectoryName(secondTarget));
            File.Copy(first, stagedFirst);
            File.Copy(second, stagedSecond);
            CommitFile(stagedFirst, firstTarget, hadFirst ? backupFirst : null);
            firstCommitted = true;
            CommitFile(stagedSecond, secondTarget);
        }
        catch
        {
            if (firstCommitted)
            {
                if (hadFirst)
                    CommitFile(backupFirst, firstTarget);
                else
                    File.Delete(firstTarget);
            }
            throw;
        }
        finally
        {
            File.Delete(stagedFirst);
            File.Delete(stagedSecond);
        }
        File.Delete(backupFirst);
    }

    private static void CopyAtomically(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        string staged = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, staged);
            CommitFile(staged, target);
        }
        finally
        {
            File.Delete(staged);
        }
    }

    private static void CommitFile(string staged, string target, string backup = null)
    {
        if (File.Exists(target))
            File.Replace(staged, target, backup);
        else
            File.Move(staged, target);
    }

    private static bool PathEquals(string left, string right) => string.Equals(left.TrimEnd(Path.DirectorySeparatorChar), right.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    private static bool IsBelow(string root, string path) => path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string RelativePath(string root, string path)
    {
        if (!IsBelow(root, path))
            throw new InvalidOperationException($"Catalog 构建目录必须位于 Remote.BuildPath 内: {path}");
        return path.Substring(root.TrimEnd(Path.DirectorySeparatorChar).Length + 1);
    }

    private static string SafeFileName(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "." || value == ".." || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || value.Contains('\\'))
            throw new ArgumentException($"无效的游戏版本: {value}");
        return value;
    }

    private static void RequireFile(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path) || new FileInfo(path).Length == 0)
            throw new FileNotFoundException($"构建产物不存在或为空: {path}", path);
    }
}
