/*--------------------------------------------------------------
 * File: ShellUtil.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/01/09 18:50:11 
 *--------------------------------------------------------------
 */

using System;
using System.Diagnostics;
using System.IO;

public static class ShellUtil 
{
    public static string Run(string scriptPath)
    {
        // Luban 和 Proto 脚本依赖 Bash，项目路径中也可能包含空格。
        var startInfo = new ProcessStartInfo("/bin/bash", "\"" + Path.GetFullPath(scriptPath).Replace("\"", "\\\"") + "\"")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var process = Process.Start(startInfo);
        // 同时读取两个管道，避免大量错误输出填满缓冲区后互相等待。
        var errors = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        string error = errors.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{Path.GetFileName(scriptPath)} 执行失败（{process.ExitCode}）\n{output}\n{error}");
        if (!string.IsNullOrWhiteSpace(error))
            Log.Warning(error);
        if (!string.IsNullOrWhiteSpace(output))
            Log.Info(output);
        return output;
    }

    public static void RunWithArgs(string scriptPath, string[] args)
    {
        string arguments = scriptPath;
        foreach (string arg in args)
        {
            arguments += " " + arg;
        }
    
        ProcessStartInfo psi = new ProcessStartInfo("/bin/sh", arguments);
        psi.UseShellExecute = false;
        psi.RedirectStandardOutput = true;
    
        Process process = Process.Start(psi);
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
    
        Log.Info(output);
    }
}