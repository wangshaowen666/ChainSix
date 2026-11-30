/*--------------------------------------------------------------
 * File: DataTableCtr.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/01/07 13:27:28
 *--------------------------------------------------------------
 */

using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using cfg;
using Luban;
using UnityEngine;

public class DataTableMgr : ManagerBase
{
    public const string SixLineLabel = "tables.sixline";

    private readonly Dictionary<string, byte[]> _tableBytes = new Dictionary<string, byte[]>();
    private readonly HashSet<string> _loadedScopes = new HashSet<string>();
    public bool IsLoaded => _tables != null;

    // 导表工具自动补全下列属性
    private cfg.Tables _tables;
    public TbSixLineRule TbSixLineRule => _tables.TbSixLineRule;
    public TbSixLineFallSpeed TbSixLineFallSpeed => _tables.TbSixLineFallSpeed;
    public TbEntity TbEntity => _tables.TbEntity;
    public TbUIPanel TbUIPanel => _tables.TbUIPanel;

    public void LoadTable()
    {
        if (_tables == null)
            _tables = new cfg.Tables(LoadByteBuf);
    }

    public void ReloadTable()
    {
        _tables = new cfg.Tables(LoadByteBuf);
    }

    public UniTask PreloadTableBytesAsync() => PreloadScopeAsync(LaunchConfig.GlobalTablesLabel);
    public UniTask PreloadSixLineAsync() => PreloadScopeAsync(SixLineLabel);

    private async UniTask PreloadScopeAsync(string label)
    {
        if (_loadedScopes.Contains(label))
            return;

        var assets = await CoreMgr.Res.PreloadWithLabel<TextAsset>(label);
        if (assets == null)
            throw new InvalidOperationException($"配置表预载失败 {label}");
        try
        {
            if (assets.Count == 0)
                throw new InvalidOperationException($"配置表批次为空 {label}");
            foreach (var asset in assets)
                _tableBytes[asset.name] = asset.bytes;
            _loadedScopes.Add(label);
            LoadTable();
        }
        finally
        {
            CoreMgr.Res.Unload(label);
        }
    }

    private ByteBuf LoadByteBuf(string file)
    {
        return _tableBytes.TryGetValue(file, out var bytes)
            ? new ByteBuf(bytes)
            : throw new InvalidOperationException($"配置表尚未预载 {file}");
    }
}
