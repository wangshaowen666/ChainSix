/*--------------------------------------------------------------
 * File: SixLineView.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/09/21 11:00:00
 *--------------------------------------------------------------
 */

using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

/// <summary>
/// 六连珠表现层：组装规则、本地驱动与己方输入，棋盘按 HUD 的竖屏槽位定位。
/// 动画按稳定棋子 ID 与逻辑轨迹分阶段播放，表现层读逻辑数据只允许 Fix.AsFloat。
/// partial 拆分：Sync = 帧对账；Anim = 视觉圈与插值；Build = 棋盘图层。
/// </summary>
public partial class SixLineView : BattleView
{
    private const float LogicStepSeconds = SixLineLogic.LogicFrameMs * .001f;
    private const int ReadyFrames = 3000 / SixLineLogic.LogicFrameMs;
    private const float CellSize = 1.4f; // 格尺寸 = 圆直径
    private static float RowPitch => SixLineLogic.RowPitch.AsFloat;
    private float BoardHeightCells => (_logic.Rows - 1) * RowPitch + 1f;

    private static float GridY(float y) => (y - .5f) * RowPitch + .5f;

    private readonly BattleMode _mode;
    private SixLineLogic _logic;
    private SlLocalDriver _driver;
    private SlTouchInput _touchInput;
    private BattlePanel _panel;
    private SixLineHud _hud;
    private SixLineHud.SpriteResources _art;
    private long _seed;
    private bool _resultRevealed;

    private BoardView _p0;
    private BoardView _p1;

    public SixLineView(BattleMode mode)
    {
        _mode = mode;
    }

    public override void Init()
    {
        // 阶段 1 本地生成种子；阶段 3 改读 Room.Seed
        _seed = GenerateSeed();
        _logic = new SixLineLogic(_seed, GameMgr.DataTable.TbSixLineRule.Get(1),
            GameMgr.DataTable.TbSixLineFallSpeed.DataList, endless: _mode == BattleMode.SixLineEndless);
        _driver = new SlLocalDriver(_logic, ReadyFrames);
        _driver.Pause();
        _touchInput = new SlTouchInput(0);
        _driver.RegisterInput(new SlKeyboardInput(0));
        _driver.RegisterInput(_touchInput);

        _driver.OnFrame += OnFrame;
        _driver.OnRenderFrame += OnRenderFrame;

        if (GameMgr.UI.HasPanel(cfg.DPnlId.BattlePanel) is BattlePanel panel)
            AttachHud(panel);
        LoadArtAsync(_driver).Forget();
        Log.Info("[六连珠] 进入战斗, 种子:", _seed);
    }

    public override void Dispose()
    {
        if (_driver != null)
        {
            _driver.OnFrame -= OnFrame;
            _driver.OnRenderFrame -= OnRenderFrame;
            _driver.Dispose();
            _driver = null;
        }
        DetachHud(_panel);
        _touchInput = null;
        _art?.Dispose();
        _art = null;
        _logic = null;
    }

    private void OnFrame(int frame)
    {
        if (_p0 != null)
            SyncPlayer(_logic.Players[0], _p0);
        if (_p1 != null)
            SyncPlayer(_logic.Players[1], _p1);

        _hud?.Refresh(_logic, !PresentationBusy());
        if (_logic.GameOver)
            Log.Info("[六连珠] 对局结束, 获胜方:", _logic.WinnerIndex, "帧:", frame);
        if (frame % 50 == 0)
            Log.Info("[六连珠][校验] 帧:", frame, "哈希:", _logic.StateHash());
    }

    private void OnRenderFrame(float alpha, float dt)
    {
        LayoutBoards();
        if (_p0 != null)
            UpdateAnims(_p0, alpha, dt);
        if (_p1 != null)
            UpdateAnims(_p1, alpha, dt);
        _hud?.UpdateEffects(dt);
        _hud?.UpdateReady(_driver.ReadyFramesRemaining, _driver.CurFrameId, _logic.GameOver);
        if (_logic.GameOver && !_resultRevealed && !PresentationBusy())
        {
            _resultRevealed = true;
            _hud?.Refresh(_logic);
        }
    }

    private bool PresentationBusy() => _p0?.Playing == true || _p1?.Playing == true;

    public void AttachHud(BattlePanel panel)
    {
        if (_logic == null || _panel == panel)
            return;
        DetachHud(_panel);
        _panel = panel;
        OpenHudWhenReady();
    }

    public void DetachHud(BattlePanel panel)
    {
        if (_panel != panel)
            return;
        _driver?.Pause();
        _hud?.Dispose();
        _hud = null;
        _panel = null;
        _p0 = null;
        _p1 = null;
    }

    private async UniTask LoadArtAsync(SlLocalDriver driver)
    {
        SixLineHud.SpriteResources art;
        try
        {
            art = await SixLineHud.SpriteResources.LoadAsync();
        }
        catch (Exception error)
        {
            Log.Error("战斗图片加载异常:", error);
            art = new SixLineHud.SpriteResources();
        }
        if (_driver != driver)
        {
            art.Dispose();
            return;
        }
        _art = art;
        OpenHudWhenReady();
        LoadBackgroundAsync(art).Forget();
    }

    private async UniTask LoadBackgroundAsync(SixLineHud.SpriteResources art)
    {
        var sprite = await art.LoadBackgroundAsync();
        if (_art == art)
            _hud?.SetBackground(sprite);
    }

    private void OpenHudWhenReady()
    {
        if (_panel == null || _art == null || _hud != null)
            return;
        _hud = _panel.CreateSixLineHud(_art, _logic.IsEndless, _touchInput,
            () => GameMgr.Battle.EnterBattle(_mode),
            () => GameMgr.Event.Send(GameEvent.ProcedureExitBattle));
        _hud.SetBackground(_art.Background);
        _p0 = BuildBoard(_hud.MainBoardSlot, "P0Board", CellSize, 0);
        _p1 = _logic.IsEndless ? null : BuildBoard(_hud.OpponentBoardSlot, "P1Board", CellSize, 1);
        SyncPlayer(_logic.Players[0], _p0);
        if (_p1 != null)
            SyncPlayer(_logic.Players[1], _p1);
        _hud.Refresh(_logic, !PresentationBusy());
        _hud.UpdateReady(_driver.ReadyFramesRemaining, _driver.CurFrameId, _logic.GameOver);
        LayoutBoards();
        _driver.Resume();
    }

    private void LayoutBoards()
    {
        if (_hud == null || !_hud.UpdateLayout())
            return;

        PlaceBoard(_p0, _hud.MainBoardSlot.rect.size);
        if (_p1 != null)
            PlaceBoard(_p1, _hud.OpponentBoardSlot.rect.size);
    }

    private void PlaceBoard(BoardView board, Vector2 slotSize)
    {
        if (slotSize.x <= 0f || slotSize.y <= 0f || slotSize.Equals(board.SlotSize))
            return;
        board.SlotSize = slotSize;
        // 顶线外仍有新生棋子，缩放时为它们预留空间。
        var size = new Vector2(_logic.Columns * board.Cell, (BoardHeightCells + 1.75f) * board.Cell);
        var scale = Mathf.Min(slotSize.x / size.x, slotSize.y / size.y);
        board.Root.localScale = new Vector3(scale, scale, 1f);
        board.Root.anchoredPosition = (slotSize - size * scale) * .5f;
    }

    private static long GenerateSeed()
    {
        return DateTime.UtcNow.Ticks;
    }
}
