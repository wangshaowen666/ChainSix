using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets.Build.Layout;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.U2D;

internal static class ResGroupAtlasCheck
{
    internal static IEnumerable<(string atlas, HashSet<string> sources)> GetAtlasSources(IEnumerable<string> paths, bool requireAllSprites)
    {
        foreach (string path in paths.Where(IsAtlasPath).Distinct().OrderBy(path => path, StringComparer.Ordinal))
        {
            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path);
            if (atlas == null)
                continue;

            var sources = new HashSet<string>(StringComparer.Ordinal);
            var spritesByPath = new Dictionary<string, HashSet<Sprite>>(StringComparer.Ordinal);
            var master = atlas.GetMasterAtlas();
            var packables = (master != null ? master : atlas).GetPackables();
            if (packables == null || packables.Length == 0)
                continue;

            foreach (var packable in packables)
            {
                if (packable == null)
                    continue;

                string sourcePath = AssetDatabase.GetAssetPath(packable);
                if (packable is DefaultAsset && AssetDatabase.IsValidFolder(sourcePath))
                {
                    foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { sourcePath }))
                        AddSpriteTexture(AssetDatabase.GUIDToAssetPath(guid));
                }
                else if (packable is Texture2D)
                {
                    AddSpriteTexture(sourcePath);
                }
                else if (packable is Sprite sprite)
                {
                    if (!spritesByPath.TryGetValue(sourcePath, out var sprites))
                        spritesByPath.Add(sourcePath, sprites = new HashSet<Sprite>());
                    sprites.Add(sprite);
                }
            }

            foreach (var pair in spritesByPath)
            {
                // 多图切片只有完整收进同一图集时，才能撤销整张源图的地址。
                if (!requireAllSprites || AssetDatabase.LoadAllAssetsAtPath(pair.Key).OfType<Sprite>().All(pair.Value.Contains))
                    sources.Add(pair.Key);
            }
            yield return (path, sources);

            void AddSpriteTexture(string texturePath)
            {
                if (AssetImporter.GetAtPath(texturePath) is TextureImporter importer && importer.textureType == TextureImporterType.Sprite)
                    sources.Add(texturePath);
            }
        }
    }

    internal static void Analyze(AddressableAssetSettings settings, List<string> warnings, List<string> infos)
    {
        var entryPaths = settings.groups.Where(group => group != null && group.GetSchema<BundledAssetGroupSchema>()?.IncludeInBuild == true)
            .SelectMany(group => group.entries).Select(entry => entry.AssetPath).ToHashSet(StringComparer.Ordinal);
        foreach (var (atlas, sources) in GetAtlasSources(entryPaths, false))
        {
            var overlaps = sources.Where(entryPaths.Contains).OrderBy(path => path, StringComparer.Ordinal).ToArray();
            if (overlaps.Length > 0)
                warnings.Add($"当前分组的图集成员有独立入口 [{Path.GetFileNameWithoutExtension(atlas)}] {FormatSources(overlaps)}");
        }

        string layoutPath = Path.Combine(Addressables.LibraryPath, "buildlayout.json");
        if (!File.Exists(layoutPath))
        {
            infos.Add("生成 Build Layout 后可核对同包源纹理。");
            return;
        }

        var layout = BuildLayout.Open(layoutPath, readHeader: false);
        try
        {
            if (layout == null || !layout.ReadFull() || !string.IsNullOrEmpty(layout.BuildError))
            {
                warnings.Add("最近一次 Build Layout 不可用，请重新构建后核对同包源纹理。");
                return;
            }

            var bundleTextures = BuildLayoutHelpers.EnumerateBundles(layout).Select(bundle => (
                bundle,
                textures: bundle.Files.SelectMany(file => file.Assets.Select(asset => (asset.AssetPath, asset.Objects))
                    .Concat(file.OtherAssets.Select(asset => (asset.AssetPath, asset.Objects))))
                    .Where(asset => asset.Objects.Any(obj => obj.AssetType == AssetType.Texture2D))
                    .Select(asset => asset.AssetPath).ToHashSet(StringComparer.Ordinal)));
            foreach (var (bundle, textures) in bundleTextures)
            {
                foreach (var (atlas, sources) in GetAtlasSources(textures, false))
                {
                    var overlaps = sources.Where(textures.Contains).OrderBy(path => path, StringComparer.Ordinal).ToArray();
                    if (overlaps.Length > 0)
                        warnings.Add($"上次构建 {layout.BuildStart:g} [{bundle.Name}] 图集 {Path.GetFileNameWithoutExtension(atlas)} 与源纹理同包，" +
                                     $"{overlaps.Length} 张源纹理 {FormatSources(overlaps)}");
                }
            }
            infos.Add($"已核对 {layout.BuildTarget} 最近一次 Build Layout（{layout.BuildStart:g}）。");
        }
        finally { layout?.Close(); }
    }

    private static bool IsAtlasPath(string path)
    {
        return path != null && (path.EndsWith(".spriteatlas", StringComparison.OrdinalIgnoreCase) ||
                                path.EndsWith(".spriteatlasv2", StringComparison.OrdinalIgnoreCase));
    }

    private static string FormatSources(IEnumerable<string> paths) => string.Join("、", paths.Select(Path.GetFileName));
}
