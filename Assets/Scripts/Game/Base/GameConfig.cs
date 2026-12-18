/*--------------------------------------------------------------
 * File: GameConfig.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/08/07 13:28:00 
 *--------------------------------------------------------------
 */

using System;
using System.Collections.Generic;

public static class GameConfig
{
    // 游戏内场景
    public const string MainScene = "Main";
    public const string BattleScene = "Battle";
    public const string NetworkScene = "Network";
    public const string TestScene = "Test";

    public const string MapCameraName = "MapCamera";
    public const string BattleCameraName = "BattleCamera";
    public const string TestCameraName = "TestCamera";
    
    public static readonly IReadOnlyList<string> SixLineDownloadKeys = Array.AsReadOnly(new[]
    {
        BattleScene, nameof(BattlePanel), SixLineHud.AtlasAddress
    });

#if UNITY_EDITOR
    // 可选资源只参与提前依赖检查，缺失时不阻止进入玩法。
    public static readonly (string Name, IReadOnlyList<string> RequiredKeys, IReadOnlyList<string> OptionalKeys)[] ResourceBatches =
    {
        ("六连珠", SixLineDownloadKeys, new[] { SixLineHud.BackgroundAddress })
    };
#endif

    #region 加载提示

    public const string TipLoadingDataTables = "正在加载配置表...";
    public const string TipDataTableLoadFailed = "配置表加载失败，请重试。";
    public const string TipLoadingScene = "正在加载场景...";

    #endregion

    // 登录服务器地址（本机调试用 localhost，真机/双端测试用局域网 IP：本机 WiFi en1 的 192.168.14.x 网段）
    public const string LoginServerUrl = "http://192.168.14.200:5049";
}