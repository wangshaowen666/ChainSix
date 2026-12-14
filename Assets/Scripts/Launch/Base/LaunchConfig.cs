/*--------------------------------------------------------------
 * File: AOTConfig.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/01/04 18:18:27 
 *--------------------------------------------------------------
 */

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public static class LaunchConfig
{
    public const string HotEntryDll = "Game";
    public const string HotEntryAddress = HotEntryDll + ".dll";
    public const string GlobalTablesLabel = "tables.global";
    public static readonly IReadOnlyList<string> AotAssemblies = Array.AsReadOnly(new[] { "mscorlib.dll", "UniTask.dll" });
    public static readonly IReadOnlyList<string> HomeDownloadKeys = Array.AsReadOnly(new[]
    {
        "Main", "MainPanel", "LoadingPanel", GlobalTablesLabel
    });
    public static readonly IReadOnlyList<string> PlayerDownloadKeys = Array.AsReadOnly(
        new[] { HotEntryAddress }.Concat(AotAssemblies).Concat(HomeDownloadKeys).ToArray());

    public const bool AllowCachedStartup = true;
    public const int InitializeTimeoutSeconds = 15;
    public const int CatalogTimeoutSeconds = 15;
    public const int CatalogRequestTimeoutSeconds = 5;
    public const int BundleRequestTimeoutSeconds = 15;
    public const int BundleRetryCount = 2;
    public const int DownloadStallTimeoutSeconds = 60;

    // 热更入口类名
    public const string HotEntryClass = "GameLaunch";
    // 热更入口方法名
    public const string HotEntryMethod = "StartGame";
    
    // 屏幕标准尺寸
    public static Vector2Int ScreenSize = new Vector2Int(1920, 1080);
    // 游戏ui根节点名
    public const string UIRoot = "UIRoot";
    // ui相机名
    public const string UICamera = "UICamera";
    public const string UICameraKey = "uiCamera";
    // 登陆界面路径
    public const string LaunchPath = "LaunchPanel/LaunchPanel";
    public const string DialogPath = "LaunchDialog/LaunchDialog";
    // 启动游戏获取服务器设置网址
    public const string ServerSettingURL = "http://localhost:6666/?CH=Api&Opt=GetServerSetting";
    // 跳过版本检查
    public const bool SkipVersionCheck = true;
    // 流程登陆界面key
    public const string LaunchPanel = "launchPanel";

    #region 启动提示

    public const string TipStartingGame = "游戏启动中...";
    public const string TipFetchingServerInfo = "获取服务器信息...";
    public const string TipCheckingResources = "正在检查资源版本...";
    public const string TipUpdatingCatalog = "正在更新资源目录...";
    public const string TipPreparingDownload = "正在计算下载量...";
    public const string TipCheckingCache = "正在检查本地资源...";
    public const string TipInitializationTimeout = "资源初始化超时，请重试。";
    public const string TipCatalogFailed = "检查资源版本失败，请检查网络后重试。";
    public const string TipCatalogUpdateFailed = "资源目录更新失败，请重试。";
    public const string TipDownloadFailed = "大厅资源加载失败，请重试。";
    public const string TipDownloadStalled = "下载长时间无进展，请检查网络后重试。";
    public const string TipDownloadHome = "下载大厅资源 {0}%  {1} / {2}";
    public const string TipLoadingGame = "正在加载游戏...";
    public const string TipStartupFailed = "启动失败，请重新打开游戏";
    public const string TipLoadComplete = "加载完成";

    #endregion
}