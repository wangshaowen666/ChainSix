using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Sirenix.OdinInspector;
using UnityEditor;

public partial class ToolBox
{
    [TitleGroup("导表工具")]
    [HorizontalGroup("导表工具/水平布局", Width = 80)]
    [Button("导表", ButtonSizes.Large)]
    public void ImportExcel()
    {
        RunGenerator("导表", editorPathConfig?.excelShellPath,
            "Tables.cs", "DataTableMgr.cs", GenerateTableProperties);
    }

    private bool HasProtoScript => editorPathConfig != null && !string.IsNullOrWhiteSpace(editorPathConfig.protoShellPath);

    [ShowIf(nameof(HasProtoScript))]
    [HorizontalGroup("导表工具/水平布局", Width = 80)]
    [Button("导 Proto", ButtonSizes.Large)]
    public void ImportProto()
    {
        RunGenerator("导 Proto", editorPathConfig?.protoShellPath,
            "NetApi.cs", "ApiRegistry.cs", GenerateApiRegistry);
    }

    private void RunGenerator(string name, string scriptPath, string sourceFile, string targetFile,
        Func<string, string, string> generate)
    {
        if (string.IsNullOrWhiteSpace(scriptPath) || !File.Exists(scriptPath))
        {
            AddLogInfo($"请在路径配置中指定有效的{name}脚本");
            return;
        }

        try
        {
            ShellUtil.Run(scriptPath);
            // 首次生成的脚本还未导入，必须在 Unity 编译新代码前完成注册文件的更新。
            string sourcePath = FindGameScript(sourceFile);
            string targetPath = FindGameScript(targetFile);
            string original = File.ReadAllText(targetPath);
            string updated = generate(File.ReadAllText(sourcePath), original);
            if (updated != original)
                File.WriteAllText(targetPath, updated);

            AddLogInfo(name + "完成");
        }
        catch (Exception ex)
        {
            AddLogInfo($"{name}失败：{ex.Message}");
            Log.Error(name + "失败", ex);
        }
        finally
        {
            AssetDatabase.Refresh();
        }
    }

    private string FindGameScript(string fileName)
    {
        string root = editorPathConfig.gameScriptRoot;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            throw new DirectoryNotFoundException($"请检查业务脚本目录：{root}");

        // 生成脚本可能在项目内有多份，禁止猜测要改写哪一份。
        string[] paths = Directory.GetFiles(root, fileName, SearchOption.AllDirectories);
        if (paths.Length == 0)
            throw new FileNotFoundException($"在 {root} 下找不到 {fileName}");
        if (paths.Length > 1)
            throw new InvalidOperationException($"存在同名脚本，请缩小业务脚本目录：{string.Join(", ", paths)}");
        return paths[0];
    }

    internal static string GenerateTableProperties(string tables, string manager)
    {
        // 同时支持 Luban 默认的只读属性和项目模板生成的延迟解析属性。
        var properties = Regex.Matches(tables,
            @"^[ \t]*public\s+(\w+)\s+(\w+)\s+(?:\{\s*get;\s*\}|=>[^;]+;)[ \t]*\r?$", RegexOptions.Multiline);
        if (properties.Count == 0)
            throw new InvalidDataException("Tables.cs 中没有可识别的表属性，已保留原有访问入口");

        var pending = new Dictionary<string, string>();
        foreach (Match property in properties)
            pending.Add(property.Groups[2].Value, property.Groups[1].Value);

        // 只维护转发给 _tables 的属性，保留其他手写成员和现有属性顺序。
        var accessors = new Regex(@"^[ \t]*public\s+(\w+)\s+(\w+)\s*=>\s*_tables\.(\w+);[ \t]*(?:\r?\n|$)", RegexOptions.Multiline);
        string result = accessors.Replace(manager, match =>
        {
            string name = match.Groups[2].Value;
            if (name != match.Groups[3].Value)
                return match.Value;
            if (!pending.TryGetValue(name, out string type) || type != match.Groups[1].Value)
                return string.Empty;
            pending.Remove(name);
            return match.Value;
        });

        var field = Regex.Match(result, @"^([ \t]*)private\s+cfg\.Tables\s+_tables;[ \t]*\r?$", RegexOptions.Multiline);
        if (!field.Success)
            throw new InvalidDataException("DataTableMgr.cs 中未找到 private cfg.Tables _tables; 声明");

        string newline = manager.Contains("\r\n") ? "\r\n" : "\n";
        var additions = new StringBuilder();
        foreach (var pair in pending)
            additions.Append(newline).Append(field.Groups[1].Value).Append($"public {pair.Value} {pair.Key} => _tables.{pair.Key};");
        return result.Insert(field.Index + field.Value.TrimEnd('\r').Length, additions.ToString());
    }

    internal static string GenerateApiRegistry(string api, string registry)
    {
        var method = Regex.Match(registry,
            @"^([ \t]*)public\s+static\s+void\s+RegisterAll\(\)\s*\{(?<body>[^{}]*)\}", RegexOptions.Multiline);
        if (!method.Success)
            throw new InvalidDataException("ApiRegistry.cs 中未找到可自动更新的 RegisterAll 方法");

        string newline = registry.Contains("\r\n") ? "\r\n" : "\n";
        string indent = method.Groups[1].Value;
        var body = new StringBuilder(newline);
        var header = new Regex(@"^\s*//\s*=====\s*(.+?)\s*=====");
        var endpoint = new Regex(@"^\s*public\s+const\s+string\s+(\w+)\s*=\s*""[^""]*""\s*;\s*//\s*(POST|GET)\b", RegexOptions.IgnoreCase);
        string group = null;
        foreach (string line in api.Split('\n'))
        {
            var title = header.Match(line);
            if (title.Success)
            {
                group = title.Groups[1].Value;
                continue;
            }
            var match = endpoint.Match(line);
            if (!match.Success)
                continue;

            if (group != null)
            {
                body.Append(indent).Append($"    // ===== {group} =====").Append(newline);
                group = null;
            }
            string name = match.Groups[1].Value;
            bool post = string.Equals(match.Groups[2].Value, "POST", StringComparison.OrdinalIgnoreCase);
            body.Append(indent).Append(post
                ? $"    RegisterPost<NetMsg.{name}Req>(NetApi.{name});"
                : $"    RegisterGet<NetMsg.{name}Resp>(NetApi.{name});").Append(newline);
        }
        if (body.Length == newline.Length)
            throw new InvalidDataException("NetApi.cs 中未找到带 POST 或 GET 注释的接口，已保留原有注册内容");

        var original = method.Groups["body"];
        return registry.Remove(original.Index, original.Length).Insert(original.Index, body.Append(indent).ToString());
    }
}
