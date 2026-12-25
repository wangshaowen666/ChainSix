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
    public bool IsLoaded => _tables != null;

    // 导表工具自动补全下列属性
    private cfg.Tables _tables;
    public TbSixLineRule TbSixLineRule => _tables.TbSixLineRule;
    public TbSixLineFallSpeed TbSixLineFallSpeed => _tables.TbSixLineFallSpeed;
    public TbEntity TbEntity => _tables.TbEntity;
    public TbUIPanel TbUIPanel => _tables.TbUIPanel;

    public async UniTask PreloadAsync()
    {
        if (IsLoaded)
            return;

        const string label = LaunchConfig.DataTableLabel;
        var assets = await CoreMgr.Res.LoadAssetsByLabelAsync<TextAsset>(label);
        if (assets == null)
            throw new InvalidOperationException($"配置表预载失败 {label}");

        try
        {
            if (assets.Count == 0)
                throw new InvalidOperationException($"配置表标签下没有资源 {label}");

            _tableBytes = new Dictionary<string, byte[]>(assets.Count);
            foreach (var asset in assets)
                _tableBytes.Add(asset.name, asset.bytes);

            var tables = new cfg.Tables(LoadByteBuf);
            // 预加载的是所有表的二进制数据。显式添加下方代码会直接触发二进制到对应C#对象的解析，现在采用的是业务按需解析
            //_ = tables.TbUIPanel;
            _tables = tables;
        }
        finally
        {
            CoreMgr.Res.Unload(label);
        }
    }

    private ByteBuf LoadByteBuf(string file)
    {
        if (!_tableBytes.TryGetValue(file, out var bytes))
            throw new InvalidOperationException($"配置表不存在 {file}");

        return new ByteBuf(bytes);
    }
}
