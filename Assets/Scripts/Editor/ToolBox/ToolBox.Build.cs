/*--------------------------------------------------------------
 * File: ToolBox.Build.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/01/19 11:07:23 
 *--------------------------------------------------------------
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HybridCLR.Editor.Commands;
using HybridCLR.Editor.Meta;
using HybridCLR.Editor.Settings;
using Sirenix.OdinInspector;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Build.Player;
using UnityEditor.Build.Reporting;
using UnityEditor.Compilation;
using UnityEditorInternal;
using UnityEngine;

public partial class ToolBox
{
    [TitleGroup("打包工具")]
    [HorizontalGroup("打包工具/水平布局", width:100)]
    [Button("构建热更Bundle", ButtonSizes.Large)]
    [GUIColor(0, 1, 0)]
    public void UpdateBuild()
    {
        BuildAndPublishBundles(true);
    }

    [HorizontalGroup("打包工具/水平布局", width:100)]
    [Button("构建新Bundle", ButtonSizes.Large)]
    public void NewBuild()
    {
        if (!EditorUtility.DisplayDialog(
            "确认构建新 Bundle",
            $"全量构建会重新生成 HybridCLR 和 Addressables 产物，并发布版本 {PlayerSettings.bundleVersion} 的 Catalog。已上线版本请使用热更构建。",
            "确定", "取消"))
        {
            return;
        }
        BuildAndPublishBundles(false);
    }

    private void BuildAndPublishBundles(bool contentUpdate)
    {
        try
        {
            if (EditorApplication.isCompiling)
                throw new InvalidOperationException("代码正在编译，请等待编辑器编译完成");
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
                throw new InvalidOperationException("未找到 Addressables 设置");
            if (editorPathConfig == null || string.IsNullOrWhiteSpace(editorPathConfig.remotePath) || string.IsNullOrWhiteSpace(editorPathConfig.dllTargetPath))
                throw new InvalidOperationException("请配置 DLL 目标目录和服务器目录");

            string statePath = null;
            AddressablesContentState baseline = null;
            if (contentUpdate)
            {
                (statePath, baseline) = ResBundleRelease.LoadBaseline(settings);
                ResBundleRelease.ValidateLayout(settings, statePath);
            }

            // 首次构建前，受校验的热更程序集和 AOT 文件可能尚未生成。
            PrepareDll(contentUpdate, statePath);
            if (!SyncResGroups(true, contentUpdate))
                return;

            ProjectConfigData.GenerateBuildLayout = true;
            AddressablesPlayerBuildResult result;
            if (contentUpdate)
            {
                ResBundleRelease.ValidateLayout(settings, statePath);
                result = BuildContentUpdate(settings, statePath);
            }
            else
            {
                AddressableAssetSettings.BuildPlayerContent(out result);
            }
            if (result == null || !string.IsNullOrEmpty(result.Error))
                throw new InvalidOperationException(result?.Error ?? "Addressables 未返回构建结果");

            if (!contentUpdate)
            {
                statePath = ContentUpdateScript.GetContentStateDataPath(false, settings);
                baseline = ResBundleRelease.ReadState(statePath, settings);
            }
            ResBundleRelease.Publish(settings, result, baseline.playerVersion, editorPathConfig.remotePath);
            if (!contentUpdate)
                ResBundleRelease.ArchiveBaseline(settings, statePath, editorPathConfig.dllTargetPath);
            AddLogInfo($"{(contentUpdate ? "热更" : "全量")} Bundle 发布完成: {baseline.playerVersion}");
        }
        catch (Exception ex)
        {
            AddLogInfo($"Bundle 构建或发布流程中止: {ex.Message}");
            Log.Error(ex);
        }
    }

    [HorizontalGroup("打包工具/水平布局", width:80)]
    [Button("构建安装包", ButtonSizes.Large)]
    public void BuildPackage()
    {
        try
        {
            if (EditorApplication.isCompiling)
            {
                AddLogInfo("错误：代码正在编译中，请等待编译完成后再进行构建");
                return;
            }
            
            ResBundleRelease.ValidatePlayerDlls(AddressableAssetSettingsDefaultObject.Settings);
            string projectRootPath = Directory.GetParent(Application.dataPath)?.FullName;
            BuildTarget buildTarget = EditorUserBuildSettings.activeBuildTarget;
            
            string outputFileName = GetPlayerOutputName(PlayerSettings.productName, buildTarget);
            string outputPath = Path.Combine(projectRootPath, "Builds", buildTarget.ToString(), outputFileName);
            
            string outputDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
            {
                Directory.CreateDirectory(outputDir);
            }
            
            AddLogInfo($"开始构建安装包，目标平台：{buildTarget}");
            AddLogInfo($"输出路径：{outputPath}");
            
            BuildPlayerOptions buildOptions = new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes
                    .Where(scene => scene.enabled)
                    .Select(scene => scene.path)
                    .ToArray(),
                locationPathName = outputPath,
                target = buildTarget,
                options = BuildOptions.None
            };
            
            BuildReport report = BuildPipeline.BuildPlayer(buildOptions);
            
            if (report.summary.result == BuildResult.Succeeded)
            {
                AddLogInfo($"安装包构建成功！总耗时：{report.summary.totalTime.TotalSeconds:F2}秒");
                
                string buildDir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(buildDir) && Directory.Exists(buildDir))
                {
                    EditorUtility.RevealInFinder(buildDir);
                }
            }
            else
            {
                AddLogInfo("错误：安装包构建失败");
            }
        }
        catch (Exception ex)
        {
            AddLogInfo($"构建安装包时发生异常：{ex.Message}");
            Log.Error($"构建安装包失败：{ex}");
        }
    }

    internal static string GetPlayerOutputName(string productName, BuildTarget target)
    {
        string name = productName?.Trim();
        if (string.IsNullOrEmpty(name) || name == "." || name == ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.IndexOfAny("\\:*?\"<>|".ToCharArray()) >= 0)
            throw new InvalidOperationException("请在 Player Settings 中设置可用作文件名的 Product Name");

        return target switch
        {
            BuildTarget.StandaloneWindows64 or BuildTarget.StandaloneWindows => name + ".exe",
            BuildTarget.StandaloneOSX => name + ".app",
            BuildTarget.Android => name + ".apk",
            _ => name + "_" + target
        };
    }

    // SDK 在不同版本和目标平台下注册的菜单可能不同，只展示实际可用的入口。
    private static readonly Lazy<string> WeChatMenu = new Lazy<string>(() => TypeCache.GetMethodsWithAttribute<MenuItem>()
        .SelectMany(method => method.GetCustomAttributes(typeof(MenuItem), false).Cast<MenuItem>())
        .Where(item => !item.validate)
        .Select(item => item.menuItem)
        .FirstOrDefault(path => path.Replace(" ", "") == "微信小游戏/转换小游戏"));

    private bool CanBuildWeChat => !string.IsNullOrEmpty(WeChatMenu.Value);

    [ShowIf(nameof(CanBuildWeChat))]
    [HorizontalGroup("打包工具/水平布局", width: 100)]
    [Button("微信小游戏包", ButtonSizes.Large)]
    public void BuildVXPackage()
    {
        if (!CanBuildWeChat || !EditorApplication.ExecuteMenuItem(WeChatMenu.Value))
            AddLogInfo("未找到微信小游戏转换入口，请检查 SDK 和当前构建平台");
    }

    [HorizontalGroup("打包工具/同步布局", width: 100)]
    [Button("预览分组差异", ButtonSizes.Large)]
    public void PreviewResGroupButton()
    {
        SyncResGroups(false);
    }

    [HorizontalGroup("打包工具/同步布局", width: 100)]
    [Button("同步资源分组", ButtonSizes.Large)]
    public void SyncResGroupButton()
    {
        SyncResGroups();
    }

    [HorizontalGroup("打包工具/同步布局", width: 100)]
    [Button("分析重复依赖", ButtonSizes.Large)]
    public void AnalyzeResGroupButton()
    {
        ResGroupSyncer.AnalyzeAndReport(AddLogInfo);
    }

    private bool SyncResGroups(bool apply = true, bool contentUpdate = false)
    {
        return ResGroupSyncer.SyncAndReport(AddLogInfo, apply, contentUpdate);
    }

    private static AddressablesPlayerBuildResult BuildContentUpdate(AddressableAssetSettings settings, string statePath)
    {
        var modified = ContentUpdateScript.GatherModifiedEntries(settings, statePath);
        if (modified == null)
            throw new InvalidOperationException("无法读取热更基线中的资源变更");
        if (modified.Count == 0)
            return ContentUpdateScript.BuildContentUpdate(settings, statePath);

        var originalGroups = modified.GroupBy(entry => entry.parentGroup)
            .ToDictionary(group => group.Key, group => group.ToList());
        var originalBundleIds = modified.ToDictionary(entry => entry, entry => entry.BundleFileId);
        var existingGroups = settings.groups.ToHashSet();
        try
        {
            ContentUpdateScript.CreateContentUpdateGroup(settings, modified, ResGroupRuleConfig.ContentUpdateGroupPrefix);
            // 临时热更组在分组同步之后才创建，需补上同一份远端请求参数。
            var schema = modified[0].parentGroup.GetSchema<BundledAssetGroupSchema>();
            ResGroupRuleConfig.Load().ApplyBundleRequests(schema);
            return ContentUpdateScript.BuildContentUpdate(settings, statePath);
        }
        finally
        {
            foreach (var pair in originalGroups)
                settings.MoveEntries(pair.Value, pair.Key);
            foreach (var pair in originalBundleIds)
                pair.Key.BundleFileId = pair.Value;
            foreach (var group in settings.groups.Where(group => group != null && !existingGroups.Contains(group)
                         && group.Name.StartsWith(ResGroupRuleConfig.ContentUpdateGroupPrefix, StringComparison.Ordinal)).ToList())
                settings.RemoveGroup(group);
            AssetDatabase.SaveAssets();
        }
    }

    private void SyncHotDlls()
    {
        var dlls = LaunchConfig.HotDlls;
        if (dlls.Count == 0 || dlls.Distinct(StringComparer.OrdinalIgnoreCase).Count() != dlls.Count)
            throw new InvalidOperationException("HotDlls 不能为空或包含重复程序集");
        if (dlls.Intersect(LaunchConfig.AotDlls, StringComparer.OrdinalIgnoreCase).Any())
            throw new InvalidOperationException("同一程序集不能同时配置在 HotDlls 和 AotDlls 中");

        var settings = HybridCLRSettings.Instance;
        var definitions = new AssemblyDefinitionAsset[dlls.Count];
        for (int i = 0; i < dlls.Count; i++)
        {
            string name = Path.GetFileNameWithoutExtension(dlls[i]);
            if (string.IsNullOrWhiteSpace(name) || dlls[i] != name + ".dll")
                throw new InvalidOperationException($"无效的热更 DLL 文件名 {dlls[i]}");
            if (settings.preserveHotUpdateAssemblies?.Contains(name) == true)
                throw new InvalidOperationException($"{name} 已在 HybridCLR 的预留程序集列表中，请先解除冲突");

            string path = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(name);
            if (!string.IsNullOrEmpty(path))
                definitions[i] = AssetDatabase.LoadAssetAtPath<AssemblyDefinitionAsset>(path);
            if (!definitions[i])
                throw new InvalidOperationException($"找不到 {dlls[i]} 对应的 .asmdef，请检查程序集名称");
        }

        // HybridCLR 会合并两份列表，按名称重复登记会使打包失败。
        if (settings.hotUpdateAssemblyDefinitions?.SequenceEqual(definitions) == true &&
            settings.hotUpdateAssemblies is { Length: 0 })
            return;

        settings.hotUpdateAssemblyDefinitions = definitions;
        settings.hotUpdateAssemblies = Array.Empty<string>();
        HybridCLRSettings.Save();
        AddLogInfo($"已同步 HybridCLR 热更程序集 {string.Join(", ", dlls)}");
    }

    private void PrepareDll(bool contentUpdate, string baselinePath)
    {
        BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
        if (!contentUpdate)
        {
            if (string.IsNullOrWhiteSpace(editorPathConfig.dllSourcePath))
                throw new InvalidOperationException("请配置 HybridCLR DLL 源目录");
            SyncHotDlls();
            PrebuildCommand.GenerateAll();
            CopyDll(HybridCLR.Editor.SettingsUtil.GetAssembliesPostIl2CppStripDir(target), LaunchConfig.AotDlls);
            CopyHotDlls(Path.Combine(editorPathConfig.dllSourcePath, target.ToString()));
            AssetDatabase.Refresh();
            return;
        }

        string folder = Path.GetFullPath(Path.Combine("Temp", "HotUpdate", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(folder);
        try
        {
            var compilation = PlayerBuildInterface.CompilePlayerScripts(new ScriptCompilationSettings
            {
                target = target,
                group = BuildPipeline.GetBuildTargetGroup(target),
                options = EditorUserBuildSettings.development ? ScriptCompilationOptions.DevelopmentBuild : ScriptCompilationOptions.None
            }, folder);
            if (compilation.assemblies == null || compilation.assemblies.Count == 0)
                throw new InvalidOperationException("热更 DLL 编译未生成产物");
            // 远端补充文件须匹配本次热更所对应的主包基线。
            CopyDll(ResBundleRelease.GetAotArchivePath(baselinePath), LaunchConfig.AotDlls);
            CopyHotDlls(folder);
            AssetDatabase.Refresh();
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private void CopyHotDlls(string source)
    {
        var dlls = LaunchConfig.HotDlls;
        if (dlls.Count > 1)
        {
            // 按真机加载顺序校验，避免依赖错误直到启动时才暴露。
            var names = dlls.Select(Path.GetFileNameWithoutExtension).ToArray();
            var sorted = AssemblySorter.SortAssemblyByReferenceOrder(names, new PathAssemblyResolver(source));
            if (!names.SequenceEqual(sorted))
                throw new InvalidOperationException($"请按依赖顺序调整 HotDlls，入口程序集须在首位。当前依赖顺序为 {string.Join(" → ", sorted)}");
        }
        CopyDll(source, dlls);
    }

    private void CopyDll(string source, IReadOnlyList<string> dlls)
    {
        foreach (string dll in dlls)
        {
            string sourcePath = Path.Combine(source, dll);
            if (!File.Exists(sourcePath) || new FileInfo(sourcePath).Length == 0)
                throw new FileNotFoundException($"缺少本次构建所需的 DLL: {sourcePath}", sourcePath);
        }
        Directory.CreateDirectory(editorPathConfig.dllTargetPath);
        foreach (string dll in dlls)
        {
            File.Copy(Path.Combine(source, dll), Path.Combine(editorPathConfig.dllTargetPath, dll + ".bytes"), true);
            AddLogInfo("同步 DLL: " + dll);
        }
    }
}
