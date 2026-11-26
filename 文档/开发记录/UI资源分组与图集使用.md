# UI 资源分组与图集使用

## 日常怎么放资源

| 使用场景 | 推荐做法 | 需要配置什么 |
| --- | --- | --- |
| 面板固定图片、状态图只有少量几张 | 放在 `UI/<面板>/Sprites`，在 Prefab 序列化引用。数量上来后按同屏使用情况打面板图集 | 面板 Prefab 仍用原来的文件名地址 |
| 面板运行时按 ID 换大量图片 | 把同屏且更新节奏接近的图片打进图集，用 `图集地址 + Sprite 名` 定位 | 目录规则收集 SpriteAtlas，对应图片放进图集的 `Objects for Packing` |
| 公共按钮、九宫格底板、小型通用控件 | 放在 `UI/Common`，跨面板反复使用的图片打 `CommonControlsAtlas` | 共享图集本身成为 `Remote_Common` 的条目 |
| 背包、奖励、商店共用的道具图标，或内置头像 | 放在 `UIIcons`，按同屏组合、使用频率和更新批次分图集 | 目录规则收集图集，业务侧用道具或头像 ID 查图 |
| 大背景、独立立绘、低频且按个访问的高清图 | 放在独立图片目录，需要运行时按地址加载的文件统一收集 | 为该目录配置图片扩展名和相对路径地址。包边界按加载情况选小组或 `PackSeparately` |
| 用户上传头像、在线图片 | 以 URL 按需请求，按显示尺寸约束解码和缓存 | 使用独立的网络图片缓存，按界面生命周期释放显示引用 |

单资源例外适合旧地址兼容、个别跨组或撤销条目。连续增加一批同类资源时，优先补一条目录规则。只有 Prefab 引用的源图，本身可作为依赖进入构建。跨 Bundle 共用图集时，显式收集图集有助于固定图集资产所在的包。以实际 Build Layout 确认贴图的位置和重复情况。 [Addressables SpriteAtlas 打包规则](https://docs.unity3d.com/Packages/com.unity.addressables@1.22/manual/AddressablesAndSpriteAtlases.html)

## 在 ToolBox 里怎么配置

现有 UI 规则从 `Assets/Res/UI` 收集 `.prefab`，直接子文件夹生成 `Remote_<文件夹名>`。第一次引入面板图集或 Common 图集时，把这条规则的扩展名改为 `.prefab,.spriteatlas,.spriteatlasv2`，地址规则继续选 `FileName`。以后新增面板和图集直接按目录放置。 [当前分组配置](../../Assets/Res/Config/ResGroupRuleConfig.asset)

| 资产路径示例（相对项目根目录） | 组 | Addressables 地址 |
| --- | --- | --- |
| `Assets/Res/UI/ShopPanel/ShopPanel.prefab` | `Remote_ShopPanel` | `ShopPanel` |
| `Assets/Res/UI/ShopPanel/Atlases/ShopPanelAtlas.spriteatlasv2` | `Remote_ShopPanel` | `ShopPanelAtlas` |
| `Assets/Res/UI/Common/Atlases/CommonControlsAtlas.spriteatlasv2` | `Remote_Common` | `CommonControlsAtlas` |
| `Assets/Res/UI/Common/Sprites/Btn_Primary.png` | 由图集和 Prefab 引用决定 | 通过 `CommonControlsAtlas` 取 `Btn_Primary` |

面板加载读取 `TbUIPanel` 中的 `Name`。图集资源建议使用 `模块名 + Atlas` 命名，避免图集和 Prefab 去扩展名后地址相同。`Common` 目录只放确实需要跨面板复用的控件和图片。大型道具图标库可以独立于 `CommonControlsAtlas`，避免打开普通面板就加载图标库。 [面板加载入口](../../Assets/Scripts/Game/UI/UIMgr.cs#L128)

图标库需要单独分包时，在建好 `Assets/Res/UIIcons` 后添加下面这条目录规则。只有出现独立动态图片需求时再添加表中的第二条。

| 资源目录 | 子文件夹即组名 | 组名前缀 | 仅限扩展名 | 地址规则 |
| --- | --- | --- | --- | --- |
| `Assets/Res/UIIcons` | 开启 | `Remote_UIIcons_` | `.spriteatlas,.spriteatlasv2` | `RelativeToResRoot` |
| `Assets/Res/UIImages` | 开启 | `Remote_UIImages_` | `.png,.jpg,.jpeg` | `RelativeToResRoot` |

例如 `Assets/Res/UIIcons/Items/ItemsCoreAtlas.spriteatlasv2` 进入 `Remote_UIIcons_Items`，地址为 `UIIcons/Items/ItemsCoreAtlas`。同一组里有多张图集时，默认 `PackTogether` 会一起下载该组的资源。有独立加载或更新需求时，可以给 `Remote_UIIcons_` 或某个精确组设置 `PackSeparately`，让每张显式图集各成一包。配置后执行「预览分组差异」→「同步资源分组」。改动已发布组的物理分包策略时，按全量发布基线流程交付。 [资源分组与发布](资源分组与发布.md)

## 动态换图的加载和释放

- 内置图标以业务 ID 映射到图集地址和 Sprite 名。通过 `CoreMgr.Res.LoadAsync<SpriteAtlas>` 加载图集，用 `SpriteAtlas.GetSprite` 取图，再赋给 `Image.sprite`。Sprite 名在同一图集内保持唯一。精确到单图且确实需要独立加载的 Sprite Single 资源，可通过 `CoreMgr.Res.LoadAsync<Sprite>` 加载。
- 道具列表按界面或图标缓存持有图集，每个列表单元复用同一图集实例。`GetSprite` 返回 Sprite 副本，按图集地址和 Sprite 名缓存按需创建的副本。在没有引用时销毁自己创建的副本，并用 `CoreMgr.Res.Unload` 配对释放图集。异步换图完成时校验单元仍绑定当前 ID，避免滚动复用时显示上一条数据的图片。 [资源加载与引用计数](../../Assets/Scripts/Framework/Module/Res/AddressableLoader.cs#L23) · [Unity GetSprite](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/U2D.SpriteAtlas.GetSprite.html)
- 在使用真实 Bundle 的 Play Mode 和目标平台检查静态引用与动态换图。若关闭 `Include in Build` 以按需分发图集，Prefab 上已引用的 Sprite 还需要验证运行时图集绑定。需要延迟绑定时使用 `SpriteAtlasManager.atlasRequested`。直接从已加载图集取 Sprite 再赋值是动态图片的另一条路径。 [Unity SpriteAtlas Late Binding](https://docs.unity3d.com/2022.3/Documentation/Manual/LateBinding.html)

## Common 图集与合批怎么取舍

默认把按钮底板保留在一张小型 Common 图集。UGUI 合批看运行时纹理页、材质与裁剪状态，也受 Canvas 和实际绘制顺序影响。相同图集可能有多张纹理页，多个 Bundle 也可以引用同一张纹理。把 Common 和面板图集合进同一个 Bundle，仍然可能发生纹理切换。

1. 先在高频界面看 Frame Debugger 和 UI Details Profiler。定位断批发生在图片、TMP 字体、Mask 裁剪、特殊材质还是 Canvas 边界。只复用按钮底板纹理，只能消除这类纹理切换造成的断批。
2. 如果同一个列表里很多按钮底板与面板图标交错，且叠放关系要求 `底板 → 图标 → 底板 → 图标`，纹理切换会增加批次。能保持视觉层级、遮罩和点击顺序时，可以试着集中绘制底板，再绘制图标和文字。UGUI 有时能重排不重叠的元素，以实际批次为准。
3. 在目标低端设备上对比滚动列表、弹窗叠加等典型场景。看 UI CPU、GPU 帧耗时与批次变化，同时记录图集页数、纹理内存、下载和热更字节。优先让 Frame Debugger 确认瓶颈来自 Common 纹理切换，再对少数确有收益的高频界面考虑本地副本。采用副本时，使用独立 Sprite 资产或显式的图集绑定，让所加载的纹理页可预测。把同一个源 Sprite 同时塞进两个自动加载的图集会让图集选择变得难以控制。 [Unity UI Details Profiler](https://docs.unity3d.com/2022.3/Documentation/Manual/ProfilerUI.html) · [一个 Sprite 在两个图集中的行为](https://docs.unity3d.com/2022.3/Documentation/Manual/SpriteAtlasScenarios.html)

## 大量道具与头像怎么分图集

- **适合打图集**。高频同屏、尺寸小、重复使用的内置图标，比如背包、奖励弹窗和商店都使用的基础道具图标，可共享一张或几张图集。某个画面同屏的图标尽量落在相同纹理页。
- **适合按批拆图集**。基础道具、赛季活动、限定头像分别使用和更新时，各用独立图集。玩家只看某张活动图标时，加载成本取决于该图标所在图集及所在 Bundle。比较常见页面一次触发几个图集、各需要多少字节和纹理内存，避免过细分导致一屏频繁切换纹理。
- **适合独立加载**。少量稀疏访问的大幅高清头像、立绘和网络来源图片，按项或小批加载更有利于控制内存。大型头像选择列表可给缩略图做图集，详情用独立高清图。

验收时分别看 Build Layout 的下载体积和依赖、Frame Debugger 的实际断批原因，以及目标机上的内存和帧耗时。三项指标分别决定包怎么拆、图怎么装、特例是否值得长期维护。 [Unity 图集体积与加载建议](https://docs.unity3d.com/2022.3/Documentation/Manual/SpriteAtlasWorkflow.html)
