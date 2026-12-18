/*--------------------------------------------------------------
 * File: EditorPathConfig.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/01/12 11:00:00 
 *--------------------------------------------------------------
 */

using UnityEngine;
using Sirenix.OdinInspector;

[CreateAssetMenu(fileName = "EditorPathConfig", menuName = "Game/EditorPathConfig")]
public class EditorPathConfig : ScriptableObject
{
    [Title("服务器路径")]
    [FolderPath(AbsolutePath = true)]
    public string remotePath = "";
    
    [Title("热更dll源目录")]
    [FolderPath(AbsolutePath = true)]
    public string dllSourcePath = "";
    
    [Title("热更dll目标目录")]
    [FolderPath(AbsolutePath = true)]
    public string dllTargetPath = "";
    
    [Title("业务脚本目录")]
    [Tooltip("导表和导协议时在此目录下按文件名查找生成代码及注册脚本。")]
    [FolderPath(RequireExistingPath = true)]
    public string gameScriptRoot = "Assets/Scripts/Game";

    [Title("Luban 导表脚本")]
    [FilePath(AbsolutePath = true)]
    public string excelShellPath = "";
    
    [Title("Proto 导出脚本（可选）")]
    [Tooltip("未配置脚本时，工具箱隐藏导 Proto 按钮。")]
    [FilePath(AbsolutePath = true)]
    public string protoShellPath = "";
}
