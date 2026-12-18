/*--------------------------------------------------------------
 * File: DataTableMgr.cs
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
    private Dictionary<string, byte[]> _tableBytes;
    public bool IsLoaded => _tableBytes != null;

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

    public async UniTask PreloadTableBytesAsync()
    {
        if (IsLoaded)
            return;

        const string label = LaunchConfig.DataTableLabel;
        var assets = await CoreMgr.Res.PreloadWithLabel<TextAsset>(label);
        if (assets == null)
            throw new InvalidOperationException($"配置表预载失败 {label}");

        try
        {
            if (assets.Count == 0)
                throw new InvalidOperationException($"配置表标签下没有资源 {label}");

            // 全部读取成功后再标记为已加载，避免预载中途失败时跳过重试。
            var tableBytes = new Dictionary<string, byte[]>(assets.Count);
            foreach (var asset in assets)
                tableBytes.Add(asset.name, asset.bytes);

            _tableBytes = tableBytes;
            LoadTable();
        }
        finally
        {
            // Luban 按需解析缓存的字节，无需一直持有 TextAsset。
            CoreMgr.Res.Unload(label);
        }
    }

    private ByteBuf LoadByteBuf(string file)
    {
        return _tableBytes != null && _tableBytes.TryGetValue(file, out var bytes)
            ? new ByteBuf(bytes)
            : throw new InvalidOperationException($"配置表尚未预载 {file}");
    }
}
