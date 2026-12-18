using System;
using System.IO;
using UnityEditor;
using UnityEngine;

internal static class EditorConfigAsset
{
    // 配置保存位置独立于收集根目录，否则首次加载时无法确定去哪里读取根目录。
    internal const string Folder = "Assets/Res/Config";

    internal static T Load<T>(bool createIfMissing = false) where T : ScriptableObject
    {
        string path = $"{Folder}/{typeof(T).Name}.asset";
        var config = AssetDatabase.LoadAssetAtPath<T>(path);
        if (config != null)
            return config;

        string[] guids = AssetDatabase.FindAssets("t:" + typeof(T).Name, new[] { "Assets" });
        if (guids.Length == 1)
            return AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guids[0]));
        if (!createIfMissing || guids.Length > 0)
            return null;

        // CreateAsset 会覆盖同路径的已有文件，不能把加载失败当成文件缺失。
        if (File.Exists(path) || Directory.Exists(path))
            throw new InvalidOperationException($"编辑器配置路径已被占用: {path}");

        EnsureFolder(Folder);
        config = ScriptableObject.CreateInstance<T>();
        AssetDatabase.CreateAsset(config, path);
        AssetDatabase.SaveAssetIfDirty(config);
        return config;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path))
            return;

        int separator = path.LastIndexOf('/');
        if (separator < 0)
            throw new DirectoryNotFoundException(path);

        string parent = path.Substring(0, separator);
        EnsureFolder(parent);
        string guid = AssetDatabase.CreateFolder(parent, path.Substring(separator + 1));
        if (string.IsNullOrEmpty(guid) || AssetDatabase.GUIDToAssetPath(guid) != path)
            throw new IOException($"无法创建编辑器配置目录: {path}");
    }
}
