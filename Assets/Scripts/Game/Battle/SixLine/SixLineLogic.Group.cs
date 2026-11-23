/*--------------------------------------------------------------
 * File: SixLineLogic.Group.cs
 * Author: Wsw
 * Feedback: 614270423@qq.com
 * Time: 2026/10/22 15:30:00
 *--------------------------------------------------------------
 */

/// <summary>
/// 六连珠逻辑层 · 三角组状态机（partial）：旋转、长按横移、Falling/Resting 步进、一次性结算、出子。
/// 结算后的沉降与消除见 Settle / Match。
/// </summary>
public partial class SixLineLogic
{
    private static readonly Fix Third = Fix.One / Fix.FromInt(3);

    private bool TryRotate(Player p, int step)
    {
        var tri = p.Tri;
        var next = (tri.Rotation + step) % 6;
        // 翻转 ▲/▽ 时保持重心不动，否则视觉上每次旋转都会上下跳动。
        var nextY = tri.Y + ((tri.Rotation & 1) == 0 ? -Third : Third);
        if (!BallsFit(p.Board, next, tri.X, nextY))
        {
            LastReject = RejectReason.RotationBlocked;
            return false;
        }
        tri.Rotation = next;
        tri.RotationTurns += step == 1 ? 1 : -1;
        tri.Y = nextY;
        return true;
    }

    private bool BallsFit(Board board, int rotation, Fix x, Fix y)
    {
        if (x < Fix.Zero || x > Fix.FromInt(Columns - 2) || y < Fix.Zero)
            return false;
        for (int ball = 0; ball < 3; ball++)
        {
            BallPosition(rotation, x, y, ball, out var bx, out var by);
            for (int i = 0; i < TotalCells; i++)
            {
                if (board.Cells[i] == EmptyColor)
                    continue;
                var dx = bx - CellCenterX(_rowOf[i], _colOf[i]);
                var dy = by - CellY(_rowOf[i]);
                if (dx * dx + dy * dy < BallTouchSq - Fix.FromRaw(4))
                    return false;
            }
        }
        return true;
    }

    private Fix ContactY(Player p, int rotation, Fix x, Fix fromY)
    {
        var stop = Fix.Zero;
        for (int ball = 0; ball < 3; ball++)
        {
            BallOffset(rotation, ball, out var ox, out var oy);
            for (int i = 0; i < TotalCells; i++)
            {
                if (p.Board.Cells[i] == EmptyColor)
                    continue;
                var dx = x + ox - CellCenterX(_rowOf[i], _colOf[i]);
                var dxSq = dx * dx;
                if (dxSq >= BallTouchSq)
                    continue;
                var contact = Fix.FromInt(_rowOf[i]) + Half - oy + Fix.Sqrt(BallTouchSq - dxSq) / RowPitch;
                if (contact <= fromY + Fix.FromRaw(8) && contact > stop)
                    stop = contact;
            }
        }
        return stop;
    }

    /// <summary>
    /// 横移球面贴面钳位：按三球圆形外形与已占格求 X 方向贴面边界（贴住即停，不收敛格点）。
    /// 只考虑前进方向一侧的障碍，已重叠时不反向推回。
    /// </summary>
    private Fix ClampXByBalls(Player p, int rotation, Fix curX, Fix wishX, Fix y, int dir)
    {
        var cells = p.Board.Cells;
        var result = wishX;
        for (int b = 0; b < 3; b++)
        {
            BallOffset(rotation, b, out var ox, out var oy);
            var by = y + oy;
            for (int i = 0; i < TotalCells; i++)
            {
                if (cells[i] == EmptyColor)
                    continue;

                var cr = _rowOf[i];
                var dy = (by - (Fix.FromInt(cr) + Half)) * RowPitch;
                var dy2 = dy * dy;
                if (dy2 >= BallTouchSq)
                    continue; // 纵向不重叠，不构成横移约束

                var dx = Fix.Sqrt(BallTouchSq - dy2); // 该球水平方向允许的最小中心距
                var cx = CellCenterX(cr, _colOf[i]);
                if (dir > 0)
                {
                    if (cx - ox <= curX)
                        continue;
                    var limit = cx - dx - ox;
                    if (limit < result) result = limit;
                }
                else
                {
                    if (cx - ox >= curX)
                        continue;
                    var limit = cx + dx - ox;
                    if (limit > result) result = limit;
                }
            }
        }

        if (dir > 0 && result < curX) result = curX; // 已重叠：不反向推回
        if (dir < 0 && result > curX) result = curX;
        return result;
    }

    /// <summary>三角组步进：横移 -> Falling 下落/转接触 -> Resting 容错到期或加速则结算</summary>
    private void StepGroup(int absFrame, Player p)
    {
        var tri = p.Tri;
        if (tri.State == PieceState.None)
            return;

        var dir = 0;
        if (p.MoveLeftHeld)
            dir = -1;
        else if (p.MoveRightHeld)
            dir = 1;

        if (dir != 0)
        {
            var wish = tri.X + (dir > 0 ? MoveSpeed : -MoveSpeed);
            var newX = ClampXByBalls(p, tri.Rotation, tri.X, wish, tri.Y, dir);

            // 墙只限横移范围；下落接触按圆形外沿计算。
            var maxX = Fix.FromInt(SlotCount - 1);
            if (newX < Fix.FromInt(0))
                newX = Fix.FromInt(0);
            if (newX > maxX)
                newX = maxX;

            if (newX != wish)
                LastReject = RejectReason.MoveBlocked;

            tri.X = newX;
            ReevaluateContact(p);
        }

        if (tri.State == PieceState.Falling)
        {
            var stop = ContactY(p, tri.Rotation, tri.X, tri.Y);
            var nextY = tri.Y - (p.FastDropHeld ? FastFallSpeed : SlowFallSpeed);
            if (nextY <= stop)
            {
                tri.Y = stop;
                tri.State = PieceState.Resting;
                // 留出一帧显示接触，再接上锁定轨迹，短按加速松开后也不会重新等满容错。
                p.RestEndFrame = absFrame + (p.FastDropHeld ? 1 : GraceFrames);
            }
            else
                tri.Y = nextY;
            return;
        }

        if (absFrame >= p.RestEndFrame || p.FastDropHeld)
            Collapse(p);
    }

    /// <summary>移动/旋转后重判接触：出现更深合法位即脱离回 Falling，容错计时作废</summary>
    private void ReevaluateContact(Player p)
    {
        var tri = p.Tri;
        if (tri.State != PieceState.Resting)
            return;
        if (ContactY(p, tri.Rotation, tri.X, tri.Y) < tri.Y - Fix.FromRaw(8))
            tri.State = PieceState.Falling;
    }

    private enum LockPath : byte
    {
        Direct,
        HorizontalFirst,
        VerticalFirst,
    }

    public bool TryGetLanding(Player p, out int row, out int slot)
    {
        var tri = p.Tri;
        row = slot = -1;
        if (GameOver || tri.State == PieceState.None)
            return false;

        var contactY = ContactY(p, tri.Rotation, tri.X, tri.Y);
        return FindLockPlacement(p, contactY, out row, out slot, out _) && row + 1 < Rows;
    }

    internal static void GetLandingCell(int rotation, int row, int slot, int ball, out int cellRow, out int cellCol, out int colorSlot)
    {
        var up = (rotation & 1) == 0;
        cellRow = row + ((ball == 2 ? up : !up) ? 1 : 0);
        cellCol = ball == 2 ? SingleCol(cellRow, slot) : slot + ball;
        colorSlot = BallColorSlot(rotation, ball);
    }

    private bool FindLockPlacement(Player p, Fix fromY, out int row, out int slot, out LockPath path)
    {
        var tri = p.Tri;
        row = Rows;
        slot = tri.Slot;
        path = LockPath.Direct;
        var best = Fix.FromInt(100000);
        var found = false;
        for (int r = 0; r <= Rows; r++)
        {
            var targetY = Fix.FromInt(r);
            var dy = targetY - fromY;
            if (dy < -Fix.One || dy > Fix.One)
                continue;
            for (int c = 0; c < SlotCount; c++)
            {
                if (!PlacementInRow(tri.Rotation, c, r) || !PlacementEmpty(p.Board, tri.Rotation, c, r))
                    continue;
                var targetX = Fix.FromInt(c) + (((r & 1) == (tri.Rotation & 1)) ? Fix.Zero : Half);
                var dx = targetX - tri.X;
                if (dx < -Half || dx > Half)
                    continue;
                var floor = r == 0 && (tri.Rotation & 1) == 0;
                var cost = dx * dx + dy * dy * RowPitch * RowPitch;
                if (!floor && cost >= best)
                    continue;
                if (!TryLockPath(p, fromY, targetX, targetY, out var candidatePath))
                    continue;

                row = r;
                slot = c;
                path = candidatePath;
                // 地面落点可达时保持整组三角，避免吸到上方格后再拆散。
                if (floor)
                    return true;
                best = cost;
                found = true;
            }
        }
        return found;
    }

    private bool TryLockPath(Player p, Fix fromY, Fix toX, Fix toY, out LockPath path)
    {
        var tri = p.Tri;
        var fromX = tri.X;
        path = LockPath.Direct;
        if (LockSegmentClear(p, fromX, fromY, toX, toY))
            return true;
        if (fromX == toX || fromY == toY)
            return false;

        if (LockSegmentClear(p, fromX, fromY, toX, fromY) && LockSegmentClear(p, toX, fromY, toX, toY))
        {
            path = LockPath.HorizontalFirst;
            return true;
        }
        if (LockSegmentClear(p, fromX, fromY, fromX, toY) && LockSegmentClear(p, fromX, toY, toX, toY))
        {
            path = LockPath.VerticalFirst;
            return true;
        }
        return false;
    }

    private bool LockSegmentClear(Player p, Fix fromX, Fix fromY, Fix toX, Fix toY)
    {
        var dx = toX - fromX;
        var dy = (toY - fromY) * RowPitch;
        var lengthSq = dx * dx + dy * dy;
        // 给 ContactY 的定点开方留少量误差，已经贴住的支撑球不能挡住脱离方向。
        var contactSq = BallTouchSq - Fix.FromRaw(16);
        for (int ball = 0; ball < 3; ball++)
        {
            BallPosition(p.Tri.Rotation, fromX, fromY, ball, out var ballX, out var ballY);
            for (int i = 0; i < TotalCells; i++)
            {
                if (p.Board.Cells[i] == EmptyColor)
                    continue;
                var x = CellCenterX(_rowOf[i], _colOf[i]) - ballX;
                var y = CellY(_rowOf[i]) - ballY;
                if (lengthSq > Fix.Zero)
                {
                    var projection = x * dx + y * dy;
                    var t = projection <= Fix.Zero ? Fix.Zero : projection >= lengthSq ? Fix.One : projection / lengthSq;
                    x -= dx * t;
                    y -= dy * t;
                }
                if (x * x + y * y < contactSq)
                    return false;
            }
        }
        return true;
    }

    private void Collapse(Player p)
    {
        BeginPresentation(p);
        var tri = p.Tri;
        var rotation = tri.Rotation;
        if (!FindLockPlacement(p, tri.Y, out var row, out var slot, out var path))
            p.Overflow = true;
        else
        {
            for (int ball = 0; ball < 3; ball++)
            {
                GetLandingCell(rotation, row, slot, ball, out var r, out var c, out var colorSlot);
                BallPosition(rotation, tri.X, tri.Y, ball, out var fromX, out var fromY);
                Place(p, r, c, tri.Colors[colorSlot], tri.PieceIds[colorSlot], fromX, fromY, path);
            }
        }
        p.VisualEndFrame = System.Math.Max(p.VisualEndFrame, SnapFrames);
        tri.State = PieceState.None;
        SettlePass(p);
        SettleChains(p);
        p.LockedThisFrame = true;
    }

    private void Place(Player p, int row, int col, int color, int pieceId, Fix fromX, Fix fromY, LockPath path)
    {
        if (row < 0 || row >= Rows || col < 0 || col >= RowCells(row) || p.Board.Get(row, col) != EmptyColor)
        {
            p.Overflow = true;
            return;
        }
        var index = RowStart(row) + col;
        p.Board.Cells[index] = color;
        p.Board.PieceIds[index] = pieceId;
        var toX = CellCenterX(row, col);
        var toY = CellY(row);
        if (path == LockPath.Direct)
        {
            RecordVisual(p, SlVisualKind.Place, pieceId, color, fromX, fromY, toX, toY, 0, SnapFrames);
            return;
        }

        var horizontalFirst = path == LockPath.HorizontalFirst;
        var midX = horizontalFirst ? toX : fromX;
        var midY = horizontalFirst ? fromY : toY;
        RecordVisual(p, SlVisualKind.Place, pieceId, color, fromX, fromY, midX, midY, 0, SnapFrames);
        if (midY > toY)
        {
            var speed = Fix.Zero;
            var frames = FallFrames(midY - toY, ref speed);
            RecordVisual(p, SlVisualKind.Fall, pieceId, color, midX, midY, toX, toY, SnapFrames, frames);
        }
        else
            RecordVisual(p, SlVisualKind.Place, pieceId, color, midX, midY, toX, toY, SnapFrames, SnapFrames);
    }

    // ---- 出子序列 ----

    private void DrawNext(Player p)
    {
        p.GarbageReadyFrame = -1;
        var tri = p.Tri;
        for (int i = 0; i < 3; i++)
        {
            tri.Colors[i] = p.PreviewColors[i];
            tri.PieceIds[i] = p.NextPieceId++;
        }
        for (int i = 0; i < p.PreviewColors.Length - 3; i++)
            p.PreviewColors[i] = p.PreviewColors[i + 3];
        for (int i = p.PreviewColors.Length - 3; i < p.PreviewColors.Length; i++)
            p.PreviewColors[i] = p.PieceRng.NextInt(ColorMin, ColorMax + 1);
        p.SeqPos += 3;
        tri.Rotation = 0;
        tri.RotationTurns = 0;
        tri.X = Fix.FromInt(SlotCount / 2); // 默认中间列出生
        tri.Y = Fix.FromInt(Rows);         // 从棋盘顶之上起落
        tri.State = PieceState.Falling;
    }

}
