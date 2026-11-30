# 大型 Unity 项目资源分组方案

推荐采用 **Addressables + Scriptable Build Pipeline + 分平台 CDN**。以业务模块管理资源的归属和负责人，以实际加载、释放和更新行为划分 Bundle。下载批次由客户端流程定义。微信小游戏的分包、缓存和下载由平台适配层处理，业务模块继续使用同一套资源地址。

## 1. 资源、Bundle 和下载批次

| 概念 | 职责 | ChainSix 示例 |
| --- | --- | --- |
| 资源地址 | 供代码和配置稳定引用。可寻址入口统一以去掉最后一层扩展名的文件名作为地址 | `BattlePanel`、`BattlePanelAtlas`、`SlStar_Background` |
| Addressables Group | 声明交付路径、分包方式和内容更新策略 | `BattlePanel` 管理六连珠 HUD 和小图图集 |
| AssetBundle | 客户端实际下载和缓存的文件。依赖包会随加载入口一起解析 | 静态 UI 和大背景根据更新频率分开打包 |
| 下载批次 | 声明进入某个阶段所需的入口及其依赖。多个批次可共享缓存 | `Home`、`SixLineRequired`、`SixLineOptional` |

目录按业务组织。模块配置声明哪些 Prefab、Scene、SpriteAtlas 和数据文件是显式入口。Unity 通过引用收集其余依赖。默认用 `Pack Together` 按模块交付一批常用资源，有独立交付需求的场景或大资源用 `Pack Separately` 或指定到独立组。场景和普通资源即使在同一 Group 中也会分别打出 Bundle。Label 用于查询和下载集合，分包策略由组配置声明。 [Unity Addressables 分包规则](https://docs.unity3d.com/Packages/com.unity.addressables@1.22/manual/PackingGroupsAsBundles.html)

## 2. 默认分组模板

| 模板 | 典型内容 | 默认交付方式 | 粒度依据 |
| --- | --- | --- | --- |
| 启动 | 启动场景、加载提示、错误页、必要字体、与当前 Player 匹配的 AOT 数据 | 随 Player 或平台首段交付 | 弱网或远程服务异常时仍能进入启动界面和执行重试 |
| 主界面 | 进大厅前必需的主场景、导航 UI 和启动配置 | 远程，进入主界面前下载 | 按首进门槛估算依赖闭包，保证玩家能尽早操作 |
| 玩法 | 玩法场景、玩法 UI、专属角色、特效和音频 | 远程，按玩法下载 | 默认按模块聚合，体积大或单独更新的内容独立打包 |
| 共享 | 多个模块实际共用的 UI 控件、字体、图标集、材质等 | 随首个使用者或对应阶段交付 | 按共同使用者和驻留周期分组，控制共享依赖牵引范围 |
| 活动 | 赛季、限时活动、DLC、语言或高清资源 | 远程，按活动、地区或质量档选择 | 按明确的发行单位和使用阶段分批。共享稳定依赖单独归属 |
| 代码与配置 | HybridCLR DLL、Luban 二进制表、版本兼容信息 | 独立分包，由同一次发布绑定版本 | DLL、全局表、玩法表的更新频率可以不同。交付版本由发布记录统一管理 |

需要跨平台适配时，分别确定本地内容映射到安装包、小游戏主包还是平台分包，并核对缓存容量及冷下载预算。`Remote` 组可以采用官方内容更新策略。频繁更新的组使用可更新模式和较小的 Bundle。稳定的大包可以在新基线上选择 `Prevent Updates`，并验证后续静态资源变更的差分构建。随 Player 托管的本地组采用静态更新限制，按平台验收后续补丁行为。 [Unity 内容更新设置](https://docs.unity3d.com/Packages/com.unity.addressables@1.22/manual/content-update-build-settings.html)

### 用真实使用数据决定拆包

1. **加载时机**。如果 A 必须在首进下载，B 只有进入对战或活动时才用，把 A、B 拆开。若两者每次都同时使用，先合包并测请求数和加载时间。
2. **热更频率**。小配置、高频活动资源和大且稳定的贴图共处一包时，任何变更可能带来整包下载。把更新频率差异明显的资源拆开，并用单项变更构建测实际重下载字节。
3. **内存生命周期**。同一 Bundle 的依赖会随着活跃引用驻留。常驻大厅和每局回收的资源分开，场景结束后验证引用和纹理内存能回落。实际释放取决于所有资源、实例与依赖的引用计数。 [Unity Addressables 内存管理](https://docs.unity3d.com/Packages/com.unity.addressables@1.22/manual/MemoryManagement.html)
4. **共享依赖**。跨模块大图集和字体在 Build Layout 中出现明显重复时，集中为显式共享资源。少量小资源可以权衡重复字节和新增请求。共享组按使用范围分层，例如通用按钮和基础道具图标可各自交付。

## 3. 目录、入口和跨模块引用

```text
Assets/GameContent/
  Bootstrap/
    Entries/
  Home/
    Entries/
    Dependencies/
  Features/SixLine/
    Entries/
      Scenes/
      UI/
      Atlases/
      Backgrounds/
    Dependencies/
      Sprites/
  Shared/
    UIControls/
    ItemIcons/
  Events/
  Generated/
    GameCode/
    Data/
```

这是目标目录示例。每个模块配置一个稳定 ID 和负责人，按子目录与资源类型批量纳入显式入口。按文件名生成地址，同一地址在整个 Catalog 中唯一。移动目录时地址沿用，改文件名时同步修改引用。固定场景和 Prefab 入口可用带类型的 `AssetReference` 或生成的地址常量。表驱动图片可用 `图标 ID → 图集地址 + Sprite 名`。源图可以由图集管理，单张图片有独立用途时按地址收集。

模块配置可以由少量通用字段组成。

| 字段 | 六连珠示例 | 所负责的决策 |
| --- | --- | --- |
| 模块 ID、负责人、资源目录 | `SixLine`，六连珠模块负责人，`Features/SixLine` | 提供资产归属、缺漏检查和变更评审依据 |
| 入口登记 | `Scenes` 中的 Scene，`UI` 中的 Prefab，`Atlases` 中的 SpriteAtlas | 批量发现资源入口，从文件名生成地址 |
| 组策略 | 场景组和 `BattlePanel` 组，按使用范围交付 | 决定本地或远程交付、Bundle 边界及更新限制 |
| 下载批次 | `SixLineRequired` 包含场景、玩法数据和 `BattlePanel` 的完整 Bundle | 决定进入阶段前等待哪些资源，包含代码按地址加载的显式入口 |

模块内部可直接引用依赖。跨模块的强引用指向明确的共享组。大厅需要展示玩法入口时，使用大厅自己的缩略图和玩法 ID，进入玩法再解析入口。启动场景引用的资源单独审计，防止 Player、`Resources` 与远程 Bundle 同时收录同一批大图或字体。验证时看实际 Bundle 依赖闭包，确认大厅加载时只触发预期共享资源。 [Unity AssetBundle 依赖说明](https://docs.unity3d.com/Packages/com.unity.addressables@1.22/manual/AssetDependencies.html)

UI 图集按同屏和纹理页组织，下载按 Bundle 组织。Common 图集保持小且稳定。道具、头像、赛季图按同屏与热更批次拆图集。大型背景和高清立绘按需加载。面板运行时可以分别请求 Atlas 和背景，图集副本和 Addressables 句柄归所属界面或玩法管理。合批以 Frame Debugger 的纹理页、材质、遮罩和绘制顺序为准。

## 4. 以 ChainSix 为例的目标分组

| 内容 | 目标组或交付位置 | 目标加载时机 |
| --- | --- | --- |
| `Launch`、加载错误页、必要的 AOT 数据 | Player 启动内容 | 无网络时也能显示启动提示并重试 |
| `Game.dll` | `Remote.Code.Game` | 启动更新检查后，加载匹配当前 Player 基线的版本 |
| 全局 Luban 表 | `Remote.Data.Global` | 启动游戏逻辑前加载 |
| `Main` 场景、主界面 Prefab | `Remote.Home.Scene`、`Remote.Home.UI` | `Home` 阶段。需要共同交付的主界面小图与 UI 资源合包 |
| 六连珠规则、`Battle` 场景 | `Remote.Data.SixLine`、`Remote.SixLine.Scene` | 选择六连珠后，进入战斗前 |
| `BattlePanel` 与 `BattlePanelAtlas` | `BattlePanel` | `SixLineRequired`。两项独立可寻址，首版可合成一包随 HUD 一起下载 |
| `SlStar_Background` | `BattlePanel` | 随 HUD Bundle 下载，运行时通过文件名按需读取 |
| 通用按钮图集与字体 | `Shared.UIControls`、`Shared.Fonts` | 首次进入使用阶段。经依赖报告确认后提取，交付位置由首个使用阶段决定 |

当前 Luban 加载入口一次构造全部表。只把规则表放进独立 Bundle 仍会在首进取表。按玩法下载表时，需要把表加载入口按模块拆开，或让全局表继续随首进交付。HUD 和 Atlas 共用 Bundle 时，运行时仍可分别按地址加载和释放。若后续 UI 改动频繁且图集大，按补丁下载数据把 Atlas 单独拆包。战斗背景与 HUD 一起下载，HUD 创建后按地址读取背景。 [当前首进表加载](../../Assets/Scripts/Game/Procedure/ProcedurePreload.cs) · [当前 HUD 图片加载](../../Assets/Scripts/Game/Battle/SixLine/SixLineHud.cs)

```mermaid
flowchart LR
    Boot[本机启动界面] --> Catalog[检查兼容的发布版本]
    Catalog --> Home[读取代码与配置并进入主界面]
    Home --> Battle[玩家选择六连珠]
    Battle --> Needed[下载场景与 HUD 依赖]
    Needed --> Play[进入战斗]
    Play --> Release[退出时释放对局资源引用]
```

## 5. 构建、下载和发布

- **策划和美术**维护模块目录、显式入口和图集内容。模块工具展示组名、地址、预计加载阶段和差异。模块负责人维护组策略和跨模块依赖。
- **构建**生成 Addressables Group，保持生成组的身份、地址和既有分包策略稳定。预览显示新增、移组、地址变化以及受影响的下载批次。CI 检查重名地址、遗漏入口、跨模块强引用、启动依赖越界和 Bundle 循环依赖。使用 Build Layout 输出每个 Bundle 的尺寸、入口、隐式依赖与重复数据。 [Unity Build Layout Report](https://docs.unity3d.com/Packages/com.unity.addressables@1.22/manual/BuildLayoutReport.html)
- **客户端**按发布版本获取批次内的完整入口集合。先用 `GetDownloadSizeAsync` 估算未缓存的依赖，再用 `DownloadDependenciesAsync` 下载和报告字节进度。进入阶段时加载对象，退出阶段释放资源句柄和实例。必需内容使用可重试流程，非必需内容允许延后或降级。 [Unity 预下载依赖](https://docs.unity3d.com/Packages/com.unity.addressables@1.22/manual/remote-content-predownload.html)
- **版本**按平台、环境和 Player 基线隔离远程 Catalog。默认在下一次启动切换版本，待运行版本稳定后再加载资源。同一发布记录绑定 DLL、表、内容和目标客户端兼容范围。内容更新从该 Player 原始 `addressables_content_state.bin` 构建。同一基线的分包、静态策略及加载路径与发布记录一起保存。 [Unity 内容更新构建](https://docs.unity3d.com/Packages/com.unity.addressables@1.22/manual/content-update-build-create.html)
- **发布**先上传按内容命名的 Bundle 和版本化 Catalog，验证可访问性后再切换当前发布记录。客户端启动端需要支持选择对应的 Catalog。使用 Addressables 默认远程 Catalog 时，为同一 Player 基线保持其已知 URL，先发布包和 Catalog，最后发布 Hash。灰度和回滚按兼容版本切换；旧资源根据仍在服务的 Catalog 和回滚窗口清理。

## 6. 迁移和验收

1. 用目标平台构建现有基线，记录首进下载、首次进入对战的等待时间、对战退出后的纹理内存，以及只改 DLL、背景或图集时的增量下载。
2. 先用 `Home` 与 `SixLine` 验证模块目录、两段下载和运行时独立图片加载。建立新 Player 基线并保留原发布记录，验证冷缓存、热缓存、弱网重试和退出释放。
3. 通过后迁移共享 UI、其他玩法和活动。以 Build Layout 及目标机数据调整边界，逐步把分平台指标写进 CI。将日常新增资源集中在目录和模块配置，组策略变更随发布评审检查。

| 验收项 | 应观察的结果 |
| --- | --- |
| 冷缓存首进 | 下载明细里没有未进入玩法的专属场景和高清资源 |
| 首次进入六连珠 | 等待时间、请求数和峰值内存符合目标端预算，弱网可重试 |
| 仅替换战斗背景 | 战斗 HUD Bundle 随背景更新，大厅 Bundle 哈希保持稳定 |
| 只改 DLL 或一张表 | 记录实际变化的 Bundle 和客户端传输字节，确认其与预期发布单位一致 |
| 连续切场和重复进入 | 缓存可复用，已退出玩法的对象引用和内存按预期回落 |
| 灰度和回滚 | 不同 Player 基线取得匹配的 DLL、表和 Catalog，存量玩家仍可加载所需旧包 |

预算按真实目标机和网络场景确定。指标至少覆盖首进与进玩法的下载字节、请求数、等待时间 P95、纹理峰值及离场内存、热更下载字节和重复依赖字节。
